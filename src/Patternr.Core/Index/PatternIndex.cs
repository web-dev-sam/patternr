using System;
using System.Collections.Generic;
using System.IO;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Index
{
    /// <summary>Hits of a pattern in one difficulty.</summary>
    public readonly struct DifficultyHits
    {
        public DifficultyHits(int difficultyIndex, int mapIndex, string levelHash, Characteristic characteristic, Difficulty difficulty, int count, float firstSeconds)
        {
            DifficultyIndex = difficultyIndex;
            MapIndex = mapIndex;
            LevelHash = levelHash;
            Characteristic = characteristic;
            Difficulty = difficulty;
            Count = count;
            FirstSeconds = firstSeconds;
        }

        /// <summary>Position in <c>diffs.bin</c>; a map's difficulties are consecutive.</summary>
        public int DifficultyIndex { get; }

        public int MapIndex { get; }

        /// <summary>SongCore's hash of the level, upper case.</summary>
        public string LevelHash { get; }

        public Characteristic Characteristic { get; }

        public Difficulty Difficulty { get; }

        /// <summary>Places in the difficulty that play the pattern.</summary>
        public int Count { get; }

        /// <summary>Seconds into the song at which the first of them starts.</summary>
        public float FirstSeconds { get; }
    }

    /// <summary>
    /// Searches an index directory (<see cref="IndexWriter"/>, <see cref="SuffixArrayBuilder"/>). The
    /// files are memory-mapped; searching from several threads at once is safe.
    /// </summary>
    public sealed unsafe class PatternIndex : IDisposable
    {
        private readonly MappedFile _tokens;
        private readonly MappedFile _times;
        private readonly MappedFile _suffixArray;
        private readonly MappedFile _difficulties;
        private readonly MappedFile _maps;
        private readonly int _depth;

        private PatternIndex(string directory)
        {
            var files = new List<MappedFile>();
            try
            {
                files.Add(_tokens = new MappedFile(Path.Combine(directory, IndexFiles.Tokens)));
                files.Add(_times = new MappedFile(Path.Combine(directory, IndexFiles.Times)));
                files.Add(_suffixArray = new MappedFile(Path.Combine(directory, IndexFiles.SuffixArray)));
                files.Add(_difficulties = new MappedFile(Path.Combine(directory, IndexFiles.Difficulties)));
                files.Add(_maps = new MappedFile(Path.Combine(directory, IndexFiles.Maps)));
            }
            catch
            {
                files.ForEach(f => f.Dispose());
                throw;
            }
            if (_suffixArray.Length < IndexFiles.SuffixArrayHeader || *(uint*)_suffixArray.Pointer != IndexFiles.SuffixArrayMagic)
            {
                Dispose();
                throw new InvalidDataException($"{IndexFiles.SuffixArray} is not a suffix array.");
            }
            _depth = *(int*)(_suffixArray.Pointer + 4);
            SuffixCount = (_suffixArray.Length - IndexFiles.SuffixArrayHeader) / 4;
            DifficultyCount = (int)(_difficulties.Length / IndexFiles.DifficultySize);
            MapCount = (int)(_maps.Length / LevelHash.Size);
        }

        public long SuffixCount { get; }

        public int DifficultyCount { get; }

        public int MapCount { get; }

        public static PatternIndex Open(string directory) => new(directory);

        private uint* Suffixes => (uint*)(_suffixArray.Pointer + IndexFiles.SuffixArrayHeader);

        /// <summary>
        /// Every place that plays any of <paramref name="patterns"/>, counted per difficulty in
        /// difficulty order. A place is the map group a match starts at, counted once even when
        /// several patterns match there.
        /// </summary>
        /// <param name="patterns">Tokens from <see cref="PatternCompiler.Compile"/>: a pattern and its variants.</param>
        /// <param name="exact">
        /// Each pattern group matches only a map group of exactly its notes: a single red note does not
        /// match the red of a red-blue double. Otherwise a pattern group matches every map group that
        /// holds its notes, among others. Either way the pattern's groups match consecutive map groups.
        /// </param>
        public List<DifficultyHits> Search(IReadOnlyList<byte[]> patterns, bool exact)
        {
            var starts = new List<long>();
            foreach (var pattern in patterns)
            {
                Validate(pattern);
                if (exact)
                {
                    AddExact(pattern, starts);
                }
                else
                {
                    AddLoose(pattern, starts);
                }
            }

            // Difficulties are in text order, so sorted starts come difficulty by difficulty.
            starts.Sort();
            var times = (float*)_times.Pointer;
            var result = new List<DifficultyHits>();
            for (var i = 0; i < starts.Count;)
            {
                var difficulty = DifficultyAt(starts[i]);
                var end = difficulty + 1 < DifficultyCount
                    ? *(uint*)(_difficulties.Pointer + (long)(difficulty + 1) * IndexFiles.DifficultySize)
                    : _tokens.Length;
                var count = 0;
                var first = float.MaxValue;
                for (var previous = -1L; i < starts.Count && starts[i] < end; i++)
                {
                    if (starts[i] != previous)
                    {
                        previous = starts[i];
                        count++;
                        first = Math.Min(first, times[previous]);
                    }
                }
                var record = _difficulties.Pointer + (long)difficulty * IndexFiles.DifficultySize;
                var map = *(int*)(record + 4);
                result.Add(new DifficultyHits(
                    difficulty, map, LevelHash.Format(_maps.Pointer + (long)map * LevelHash.Size),
                    (Characteristic)record[8], (Difficulty)record[9], count, first));
            }
            return result;
        }

        /// <summary>Appends where the text has the pattern's tokens as whole groups.</summary>
        private void AddExact(byte[] pattern, List<long> starts)
        {
            var (lo, hi) = RangeOf(pattern);
            var t = _tokens.Pointer;
            var m = pattern.Length;
            for (var i = lo; i < hi; i++)
            {
                long position = Suffixes[i];
                // Past the sort depth first: until it matches, the suffix may end before the pattern does.
                if (Matches(position, pattern, _depth) && t[position + m] != Tokenizer.Join && (position == 0 || t[position - 1] != Tokenizer.Join))
                {
                    starts.Add(position);
                }
            }
        }

        /// <summary>
        /// Appends the start of every run of consecutive map groups that hold the pattern's groups, one
        /// for one. Candidates are the places of one anchor note, the pattern's rarest in the text: its
        /// map group is checked, then the groups before and after it.
        /// </summary>
        private void AddLoose(byte[] pattern, List<long> starts)
        {
            // Sorted like the map's groups, for Holds.
            var groups = new List<byte[]>();
            var group = new List<byte>();
            for (var k = 0; k < pattern.Length; k++)
            {
                if (pattern[k] == Tokenizer.Join)
                {
                    continue;
                }
                if (k > 0 && pattern[k - 1] != Tokenizer.Join)
                {
                    group.Sort();
                    groups.Add(group.ToArray());
                    group.Clear();
                }
                group.Add(pattern[k]);
            }
            group.Sort();
            groups.Add(group.ToArray());

            var anchorGroup = 0;
            byte anchor = 0;
            long lo = 0, hi = long.MaxValue;
            for (var g = 0; g < groups.Count; g++)
            {
                foreach (var token in groups[g])
                {
                    var (l, h) = RangeOf([token]);
                    if (h - l < hi - lo)
                    {
                        (anchorGroup, anchor, lo, hi) = (g, token, l, h);
                    }
                }
            }

            var t = _tokens.Pointer;
            for (var i = lo; i < hi; i++)
            {
                long position = Suffixes[i];
                // A note twice in one map group (sorted, so side by side): the group counts once, at its first copy.
                if (position >= 2 && t[position - 1] == Tokenizer.Join && t[position - 2] == anchor)
                {
                    continue;
                }
                var start = GroupStart(position);
                if (!Holds(start, groups[anchorGroup]))
                {
                    continue;
                }
                var matched = true;
                for (var g = anchorGroup - 1; matched && g >= 0; g--)
                {
                    matched = start > 0 && t[start - 1] != Tokenizer.End;
                    if (matched)
                    {
                        start = GroupStart(start - 1);
                        matched = Holds(start, groups[g]);
                    }
                }
                var next = GroupEnd(position);
                for (var g = anchorGroup + 1; matched && g < groups.Count; g++)
                {
                    matched = t[next] != Tokenizer.End && Holds(next, groups[g]);
                    next = GroupEnd(next);
                }
                if (matched)
                {
                    starts.Add(start);
                }
            }
        }

        /// <summary>The first token of the map group that the note at <paramref name="position"/> is in.</summary>
        private long GroupStart(long position)
        {
            var t = _tokens.Pointer;
            while (position > 0 && t[position - 1] == Tokenizer.Join)
            {
                position -= 2;
            }
            return position;
        }

        /// <summary>Just past the map group that the note at <paramref name="position"/> is in: the next group's first token, or END.</summary>
        private long GroupEnd(long position)
        {
            var t = _tokens.Pointer;
            position++;
            while (t[position] == Tokenizer.Join)
            {
                position += 2;
            }
            return position;
        }

        /// <summary>Whether the map group starting at <paramref name="start"/> has every token of the sorted <paramref name="group"/>.</summary>
        private bool Holds(long start, byte[] group)
        {
            var t = _tokens.Pointer;
            var k = 0;
            for (var position = start; ; position += 2)
            {
                var token = t[position];
                if (token == group[k])
                {
                    if (++k == group.Length)
                    {
                        return true;
                    }
                }
                else if (token > group[k])
                {
                    return false; // The group is sorted too: group[k] would have come by now.
                }
                if (t[position + 1] != Tokenizer.Join)
                {
                    return false;
                }
            }
        }

        /// <summary>The token text of one difficulty, ending in <see cref="Tokenizer.End"/>.</summary>
        public byte[] Text(int difficultyIndex)
        {
            if ((uint)difficultyIndex >= (uint)DifficultyCount)
            {
                throw new ArgumentOutOfRangeException(nameof(difficultyIndex));
            }
            long start = *(uint*)(_difficulties.Pointer + (long)difficultyIndex * IndexFiles.DifficultySize);
            var end = difficultyIndex + 1 < DifficultyCount
                ? *(uint*)(_difficulties.Pointer + (long)(difficultyIndex + 1) * IndexFiles.DifficultySize)
                : _tokens.Length;
            var text = new byte[end - start];
            for (var i = 0; i < text.Length; i++)
            {
                text[i] = _tokens.Pointer[start + i];
            }
            return text;
        }

        /// <summary>
        /// The suffixes whose first tokens, up to the sort depth, are the pattern's: a superset of its
        /// hits, known after a binary search.
        /// </summary>
        /// <remarks>Exact matching's range; loose matching searches one note's.</remarks>
        public (long Lo, long Hi) Range(byte[] pattern)
        {
            Validate(pattern);
            return RangeOf(pattern);
        }

        public void Dispose()
        {
            _tokens.Dispose();
            _times.Dispose();
            _suffixArray.Dispose();
            _difficulties.Dispose();
            _maps.Dispose();
        }

        private (long Lo, long Hi) RangeOf(byte[] pattern)
        {
            var k = Math.Min(pattern.Length, _depth);
            return (Bound(pattern, k, upper: false), Bound(pattern, k, upper: true));
        }

        /// <summary>The first suffix not below (or, for <paramref name="upper"/>, above) the pattern's first k tokens.</summary>
        private long Bound(byte[] pattern, int k, bool upper)
        {
            long lo = 0, hi = SuffixCount;
            while (lo < hi)
            {
                var mid = lo + (hi - lo) / 2;
                var order = Compare(Suffixes[mid], pattern, k);
                if (order < 0 || upper && order == 0)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        /// <summary>
        /// The suffix's first k tokens against the pattern's. A suffix that ends sooner hits END, which
        /// is above every pattern token, so the comparison never leaves its text.
        /// </summary>
        private int Compare(long position, byte[] pattern, int k)
        {
            var t = _tokens.Pointer + position;
            for (var i = 0; i < k; i++)
            {
                if (t[i] != pattern[i])
                {
                    return t[i] < pattern[i] ? -1 : 1;
                }
            }
            return 0;
        }

        /// <summary>Whether tokens from <paramref name="from"/> on match too, past the sort depth.</summary>
        private bool Matches(long position, byte[] pattern, int from)
        {
            var t = _tokens.Pointer + position;
            for (var i = from; i < pattern.Length; i++)
            {
                if (t[i] != pattern[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>The last difficulty that starts at or before <paramref name="position"/>.</summary>
        private int DifficultyAt(long position)
        {
            int lo = 0, hi = DifficultyCount - 1;
            while (lo < hi)
            {
                var mid = lo + (hi - lo + 1) / 2;
                if (*(uint*)(_difficulties.Pointer + (long)mid * IndexFiles.DifficultySize) <= position)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return lo;
        }

        /// <summary>
        /// Notes and JOINs, starting and ending with a note: anything else could read past a text's END.
        /// </summary>
        private static void Validate(byte[] pattern)
        {
            if (pattern.Length == 0 || pattern[0] > Tokenizer.OffGrid || pattern[pattern.Length - 1] > Tokenizer.OffGrid)
            {
                throw new ArgumentException("A pattern starts and ends with a note.", nameof(pattern));
            }
            foreach (var token in pattern)
            {
                if (token > Tokenizer.Join)
                {
                    throw new ArgumentException($"Token {token} can't be part of a pattern.", nameof(pattern));
                }
            }
        }
    }
}
