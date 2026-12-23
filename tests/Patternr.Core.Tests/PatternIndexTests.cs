using Patternr.Core.Index;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

internal sealed class Callback(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}

/// <summary>A scratch directory, deleted with the test.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "patternr-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

public class PatternIndexTests
{
    private const float Bpm = 120; // A beat apart, notes are separate groups.

    private static Note Red(float beat, int x, int direction = 1) => new(beat, NoteKind.Red, x, 0, direction, 0, false);

    private static Note Blue(float beat, int x, int direction = 1) => new(beat, NoteKind.Blue, x, 0, direction, 0, false);

    private static PatternNote P(Note note, bool withPrevious = false) => new(note.Kind, note.X, note.Y, note.Direction, withPrevious);

    /// <summary>A level hash made from a number: 40 hex digits.</summary>
    internal static string Hash(int number) => number.ToString("X40");

    /// <summary>An index of maps hashed <c>Hash(100)</c>, <c>Hash(101)</c>, …, each a list of Standard/Expert difficulties.</summary>
    private static PatternIndex Build(TempDirectory directory, int depth, params Note[][][] maps)
    {
        using (var writer = new IndexWriter(directory.Path))
        {
            for (var i = 0; i < maps.Length; i++)
            {
                writer.AddMap(Hash(100 + i));
                foreach (var notes in maps[i])
                {
                    var text = new List<byte>();
                    var times = new List<float>();
                    Tokenizer.Tokenize([.. notes], BpmTimeline.Constant(Bpm), text, times);
                    writer.AddDifficulty(Characteristic.Standard, Difficulty.Expert, [.. text], [.. times]);
                }
            }
        }
        SuffixArrayBuilder.Build(directory.Path, depth);
        return PatternIndex.Open(directory.Path);
    }

    private static Note Bomb(float beat, int x) => new(beat, NoteKind.Bomb, x, 0, 0, 0, false);

    private static (string Hash, int Difficulty, int Count)[] Search(PatternIndex index, params PatternNote[] pattern) =>
        [.. index.Search([PatternCompiler.Compile(pattern)], exact: true).Select(h => (h.LevelHash, h.DifficultyIndex, h.Count))];

    private static (string Hash, int Difficulty, int Count)[] Loose(PatternIndex index, params PatternNote[] pattern) =>
        [.. index.Search([PatternCompiler.Compile(pattern)], exact: false).Select(h => (h.LevelHash, h.DifficultyIndex, h.Count))];

    [Fact]
    public void LooseStepsMatchGroupsThatHoldThem()
    {
        using var directory = new TempDirectory();
        // Map 100: a wall of four blue right notes, then a red. Map 101: two of those blues, then the red.
        // Map 102: a wall of four bombs. Map 103: the same red twice at once, then a blue.
        using var index = Build(directory, SuffixArrayBuilder.DefaultDepth,
            [[Blue(1, 0, 3), Blue(1, 1, 3), Blue(1, 2, 3), Blue(1, 3, 3), Red(2, 1)]],
            [[Blue(1, 0, 3), Blue(1, 1, 3), Red(2, 1)]],
            [[Bomb(1, 0), Bomb(1, 1), Bomb(1, 2), Bomb(1, 3)]],
            [[Red(1, 1), Red(1, 1), Blue(2, 2)]]);
        PatternNote[] threeOfTheWall = [P(Blue(0, 0, 3)), P(Blue(0, 1, 3), withPrevious: true), P(Blue(0, 2, 3), withPrevious: true)];
        PatternNote[] twoBombs = [P(Bomb(0, 1)), P(Bomb(0, 2), withPrevious: true)];

        Assert.Equal([(Hash(100), 0, 1)], Loose(index, threeOfTheWall));
        Assert.Empty(Search(index, threeOfTheWall));
        Assert.Equal([(Hash(100), 0, 1)], Loose(index, [.. threeOfTheWall, P(Red(0, 1))]));
        Assert.Equal([(Hash(100), 0, 1), (Hash(101), 1, 1)], Loose(index, P(Blue(0, 1, 3)), P(Red(0, 1))));
        Assert.Equal([(Hash(102), 2, 1)], Loose(index, twoBombs));
        Assert.Empty(Search(index, twoBombs));
        // Steps still match one map group each, in a row: two notes of one group are not two steps.
        Assert.Empty(Loose(index, P(Blue(0, 0, 3)), P(Blue(0, 1, 3))));
        // A note the map has twice at once still makes one place.
        Assert.Equal([(Hash(100), 0, 1), (Hash(101), 1, 1), (Hash(103), 3, 1)], Loose(index, P(Red(0, 1))));
    }

    [Fact]
    public void PatternGroupsMatchOnlyWholeGroups()
    {
        using var directory = new TempDirectory();
        // Map 100: a red-blue double, then red, then blue. Map 101: red, red, blue.
        using var index = Build(directory, SuffixArrayBuilder.DefaultDepth,
            [[Red(1, 1), Blue(1, 2), Red(2, 1), Blue(3, 2)]],
            [[Red(1, 1), Red(2, 1), Blue(3, 2)]]);

        Assert.Equal([(Hash(100), 0, 1), (Hash(101), 1, 1)], Search(index, P(Red(0, 1)), P(Blue(0, 2))));
        // As tokens, "blue, red, blue" is inside map 100's "red JOIN blue, red, blue", but its blue is half of a double.
        Assert.Empty(Search(index, P(Blue(0, 2)), P(Red(0, 1)), P(Blue(0, 2))));
        // A single red: not the red of the double.
        Assert.Equal([(Hash(100), 0, 1), (Hash(101), 1, 2)], Search(index, P(Red(0, 1))));
        Assert.Equal([(Hash(100), 0, 1)], Search(index, P(Blue(0, 2)), P(Red(0, 1), withPrevious: true)));
    }

    [Fact]
    public void PatternsLongerThanTheSortDepthCheckTheRest()
    {
        using var directory = new TempDirectory();
        Note[] Line(int last) => [Red(1, 0), Blue(2, 1), Red(3, 2), Blue(4, last)];
        using var index = Build(directory, depth: 2, [Line(3)], [Line(0)]);
        var pattern = Line(3).Select(n => P(n)).ToArray();

        var (lo, hi) = index.Range(PatternCompiler.Compile(pattern));

        Assert.Equal(2, hi - lo); // Both maps share the first two tokens.
        Assert.Equal([(Hash(100), 0, 1)], Search(index, pattern));
    }

    [Fact]
    public void PatternsNeverSpanTwoDifficulties()
    {
        using var directory = new TempDirectory();
        using var index = Build(directory, SuffixArrayBuilder.DefaultDepth, [[Red(1, 0)], [Blue(1, 1)]]);

        Assert.Empty(Search(index, P(Red(0, 0)), P(Blue(0, 1))));
        Assert.Equal([(Hash(100), 1, 1)], Search(index, P(Blue(0, 1))));
    }

    [Fact]
    public void EmptyIndex()
    {
        using var directory = new TempDirectory();
        using var index = Build(directory, SuffixArrayBuilder.DefaultDepth);

        Assert.Empty(Search(index, P(Red(0, 0))));
    }
}

/// <summary>
/// Every local map in one index, sorted only 16 tokens deep so that patterns of up to 40 tokens are
/// longer than the depth, and built in small batches, interrupted once and resumed.
/// </summary>
public sealed class CorpusIndex : IDisposable
{
    public const int Depth = 16;

    private readonly TempDirectory _directory = new();
    private readonly Lazy<Built> _built;

    public CorpusIndex() => _built = new Lazy<Built>(Build);

    public Built Value => _built.Value;

    public void Dispose()
    {
        if (_built.IsValueCreated)
        {
            _built.Value.Index.Dispose();
        }
        _directory.Dispose();
    }

    private Built Build()
    {
        var text = new List<byte>();
        var times = new List<float>();
        var starts = new List<int>();
        var mapOf = new List<int>();
        var buffer = new List<byte>();
        var bufferTimes = new List<float>();
        using (var writer = new IndexWriter(_directory.Path))
        {
            var maps = 0;
            foreach (var map in CustomLevels.Corpus.Where(m => m.Info is not null))
            {
                writer.AddMap(PatternIndexTests.Hash(1000 + maps));
                foreach (var difficulty in map.Difficulties.Where(d => d.Error is null))
                {
                    buffer.Clear();
                    bufferTimes.Clear();
                    Tokenizer.Tokenize([.. difficulty.Notes], difficulty.Timeline, buffer, bufferTimes);
                    writer.AddDifficulty(
                        BeatmapLabels.ParseCharacteristic(difficulty.Info.Characteristic), BeatmapLabels.ParseDifficulty(difficulty.Info.Difficulty), [.. buffer], [.. bufferTimes]);
                    starts.Add(text.Count);
                    mapOf.Add(maps);
                    text.AddRange(buffer);
                    times.AddRange(bufferTimes);
                }
                maps++;
            }
        }

        using (var cancel = new CancellationTokenSource())
        {
            var reports = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => SuffixArrayBuilder.Build(
                _directory.Path, Depth, batchSize: 1 << 16, new Callback(_ => { if (++reports == 4) cancel.Cancel(); }), cancel.Token));
        }
        var resumedAt = -1.0;
        SuffixArrayBuilder.Build(_directory.Path, Depth, batchSize: 1 << 16, new Callback(p => { if (resumedAt < 0) resumedAt = p; }));

        return new Built(PatternIndex.Open(_directory.Path), [.. text], [.. times], [.. starts], [.. mapOf], resumedAt);
    }

    public sealed record Built(PatternIndex Index, byte[] Text, float[] Times, int[] Starts, int[] MapOf, double ResumedAt);
}

public class CorpusIndexTests(CorpusIndex corpus) : IClassFixture<CorpusIndex>
{
    [CustomLevelsFact]
    public void InterruptedBuildResumes() => Assert.InRange(corpus.Value.ResumedAt, 0.01, 0.99);

    /// <summary>The plan's acceptance test: the index finds what a scan of every text finds.</summary>
    [CustomLevelsFact]
    public void SearchEqualsBruteForce()
    {
        var (index, text, times, starts, mapOf, _) = corpus.Value;
        var random = new Random(4);
        var withHits = 0;
        var longWithHits = 0;
        for (var n = 0; n < 1000; n++)
        {
            var pattern = RandomPattern(random, text);

            var expected = BruteForce(pattern, text, times, starts);
            var actual = index.Search([pattern], exact: true);

            Assert.Equal(expected, actual.Select(h => (h.DifficultyIndex, h.Count, h.FirstSeconds)));
            Assert.All(actual, h => Assert.Equal((mapOf[h.DifficultyIndex], PatternIndexTests.Hash(1000 + mapOf[h.DifficultyIndex])), (h.MapIndex, h.LevelHash)));
            if (actual.Count > 0)
            {
                withHits++;
                if (pattern.Length > CorpusIndex.Depth)
                {
                    longWithHits++;
                }
            }
        }
        // Not a weak test of empty results: patterns taken from the maps are mostly found.
        Assert.InRange(withHits, 400, 1000);
        Assert.InRange(longWithHits, 100, 1000);
    }

    /// <summary>Loose matching finds what a scan of every run of groups finds, for patterns with notes left out.</summary>
    [CustomLevelsFact]
    public void LooseSearchEqualsBruteForce()
    {
        var (index, text, times, starts, mapOf, _) = corpus.Value;
        var random = new Random(5);
        var withHits = 0;
        for (var n = 0; n < 300; n++)
        {
            var groups = LeaveNotesOut(random, RandomPattern(random, text));
            var pattern = groups.SelectMany(Joined).ToArray();

            var expected = LooseBruteForce(groups, text, times, starts);
            var actual = index.Search([pattern], exact: false);

            Assert.Equal(expected, actual.Select(h => (h.DifficultyIndex, h.Count, h.FirstSeconds)));
            Assert.All(actual, h => Assert.Equal(mapOf[h.DifficultyIndex], h.MapIndex));
            withHits += actual.Count > 0 ? 1 : 0;
        }
        // Patterns from the maps are found despite the notes left out.
        Assert.InRange(withHits, 200, 300);
    }

    /// <summary>The pattern's groups, each with some of its notes left out but at least one kept.</summary>
    private static List<byte[]> LeaveNotesOut(Random random, byte[] pattern)
    {
        var groups = new List<List<byte>>();
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == Tokenizer.Join)
            {
                continue;
            }
            if (i == 0 || pattern[i - 1] != Tokenizer.Join)
            {
                groups.Add([]);
            }
            groups[^1].Add(pattern[i]);
        }
        return [.. groups.Select(g =>
        {
            var kept = g.Where(_ => random.Next(3) > 0).ToList();
            return kept.Count > 0 ? kept.ToArray() : [g[random.Next(g.Count)]];
        })];
    }

    private static IEnumerable<byte> Joined(byte[] group) => group.SelectMany((t, i) => i == 0 ? [t] : new[] { Tokenizer.Join, t });

    /// <summary>Per difficulty with places where consecutive map groups hold the pattern's groups: their count and the time of the earliest.</summary>
    private static List<(int Difficulty, int Count, float FirstSeconds)> LooseBruteForce(List<byte[]> groups, byte[] text, float[] times, int[] starts)
    {
        var sorted = groups.Select(g => g.Order().ToArray()).ToList();
        var counts = new SortedDictionary<int, (int Count, float First)>();
        for (var p = 0; p < text.Length; p++)
        {
            if (text[p] > Tokenizer.OffGrid || (p > 0 && text[p - 1] == Tokenizer.Join))
            {
                continue;
            }
            var q = p;
            var matched = true;
            foreach (var group in sorted)
            {
                if (text[q] == Tokenizer.End)
                {
                    matched = false;
                    break;
                }
                // Every token of the group, in the map group's sorted run, as a multiset.
                var k = 0;
                for (; ; q += 2)
                {
                    if (k < group.Length && text[q] == group[k])
                    {
                        k++;
                    }
                    else if (k < group.Length && text[q] > group[k])
                    {
                        matched = false;
                    }
                    if (text[q + 1] != Tokenizer.Join)
                    {
                        q++;
                        break;
                    }
                }
                if (!matched || k < group.Length)
                {
                    matched = false;
                    break;
                }
            }
            if (matched)
            {
                var difficulty = Array.BinarySearch(starts, p);
                difficulty = difficulty >= 0 ? difficulty : ~difficulty - 1;
                var (count, first) = counts.GetValueOrDefault(difficulty, (0, float.MaxValue));
                counts[difficulty] = (count + 1, Math.Min(first, times[p]));
            }
        }
        return [.. counts.Select(c => (c.Key, c.Value.Count, c.Value.First))];
    }

    /// <summary>
    /// 1 to 40 tokens: mostly taken from a map at the start of a group (found at least there), some
    /// from the middle of a group (found only elsewhere, if at all), some random.
    /// </summary>
    private static byte[] RandomPattern(Random random, byte[] text)
    {
        var length = random.Next(1, 41);
        var kind = random.Next(10);
        if (kind < 2)
        {
            var tokens = new List<byte>();
            while (tokens.Count < length)
            {
                if (tokens.Count > 0 && tokens.Count < length - 1 && random.Next(4) == 0)
                {
                    tokens.Add(Tokenizer.Join);
                }
                tokens.Add((byte)random.Next(Tokenizer.OffGrid + 1));
            }
            return [.. tokens];
        }

        int start;
        do
        {
            start = random.Next(text.Length);
        }
        while (text[start] > Tokenizer.OffGrid || (kind >= 4 && start > 0 && text[start - 1] == Tokenizer.Join));
        var end = start;
        while (end - start < length && text[end] != Tokenizer.End)
        {
            end++;
        }
        if (text[end - 1] == Tokenizer.Join)
        {
            end--;
        }
        return text[start..end];
    }

    /// <summary>Per difficulty with hits: their count and the time of the earliest.</summary>
    private static List<(int Difficulty, int Count, float FirstSeconds)> BruteForce(byte[] pattern, byte[] text, float[] times, int[] starts)
    {
        var counts = new SortedDictionary<int, (int Count, float First)>();
        for (var from = 0; ;)
        {
            var found = text.AsSpan(from).IndexOf(pattern);
            if (found < 0)
            {
                break;
            }
            var p = from + found;
            if ((p == 0 || text[p - 1] != Tokenizer.Join) && text[p + pattern.Length] != Tokenizer.Join)
            {
                var difficulty = Array.BinarySearch(starts, p);
                difficulty = difficulty >= 0 ? difficulty : ~difficulty - 1;
                var (count, first) = counts.GetValueOrDefault(difficulty, (0, float.MaxValue));
                counts[difficulty] = (count + 1, Math.Min(first, times[p]));
            }
            from = p + 1;
        }
        return [.. counts.Select(c => (c.Key, c.Value.Count, c.Value.First))];
    }
}
