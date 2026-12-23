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
        /// Every place that plays <paramref name="pattern"/> as whole groups, counted per difficulty in
        /// difficulty order. A group of the pattern never matches part of a bigger group in the map:
        /// a single red note does not match the red of a red-blue double.
        /// </summary>
        /// <param name="pattern">Tokens from <see cref="PatternCompiler.Compile"/>.</param>
        public List<DifficultyHits> Search(byte[] pattern)
        {
            Validate(pattern);
            var (lo, hi) = RangeOf(pattern);
            var t = _tokens.Pointer;
            var m = pattern.Length;
            var times = (float*)_times.Pointer;
            var hits = new List<(int Difficulty, float Seconds)>();
            for (var i = lo; i < hi; i++)
            {
                long position = Suffixes[i];
                // Past the sort depth first: until it matches, the suffix may end before the pattern does.
                if (!Matches(position, pattern, _depth) || t[position + m] == Tokenizer.Join || (position > 0 && t[position - 1] == Tokenizer.Join))
                {
                    continue;
                }
                hits.Add((DifficultyAt(position), times[position]));
            }

            hits.Sort((a, b) => a.Difficulty.CompareTo(b.Difficulty));
            var result = new List<DifficultyHits>();
            for (var i = 0; i < hits.Count;)
            {
                var difficulty = hits[i].Difficulty;
                var count = 0;
                var first = float.MaxValue;
                for (; i < hits.Count && hits[i].Difficulty == difficulty; i++)
                {
                    count++;
                    first = Math.Min(first, hits[i].Seconds);
                }
                var record = _difficulties.Pointer + (long)difficulty * IndexFiles.DifficultySize;
                var map = *(int*)(record + 4);
                result.Add(new DifficultyHits(
                    difficulty, map, LevelHash.Format(_maps.Pointer + (long)map * LevelHash.Size),
                    (Characteristic)record[8], (Difficulty)record[9], count, first));
            }
            return result;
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
