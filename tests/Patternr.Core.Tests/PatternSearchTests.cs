using Patternr.Core.Index;
using Patternr.Core.Maps;
using Patternr.Core.Search;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

public class PatternSearchTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private PatternIndex? _index;

    public void Dispose()
    {
        _index?.Dispose();
        _directory.Dispose();
    }

    private static string Hash(int number) => PatternIndexTests.Hash(number);

    private static PatternNote Red(int x, int direction, bool withPrevious = false) => new(NoteKind.Red, x, 0, direction, withPrevious);

    private static PatternNote Blue(int x, int direction, bool withPrevious = false) => new(NoteKind.Blue, x, 0, direction, withPrevious);

    /// <summary>Maps hashed 1, 2, …; each difficulty is a pattern played as a map, a beat per group.</summary>
    private PatternIndex Index(params (Characteristic Characteristic, Difficulty Difficulty, PatternNote[] Notes)[][] maps)
    {
        using (var writer = new IndexWriter(_directory.Path))
        {
            for (var i = 0; i < maps.Length; i++)
            {
                writer.AddMap(Hash(i + 1));
                foreach (var (characteristic, difficulty, notes) in maps[i])
                {
                    byte[] text = [.. PatternCompiler.Compile(notes), Tokenizer.End];
                    writer.AddDifficulty(characteristic, difficulty, text, new float[text.Length]);
                }
            }
        }
        SuffixArrayBuilder.Build(_directory.Path);
        return _index = PatternIndex.Open(_directory.Path);
    }

    private static (Characteristic, Difficulty, PatternNote[]) Expert(params PatternNote[] notes) => (Characteristic.Standard, Difficulty.Expert, notes);

    private static Votes? NoVotes(string hash) => null;

    private static (string Hash, int Hits)[] Maps(List<MapMatch> matches) => [.. matches.Select(m => (m.LevelHash, m.Hits))];

    [Fact]
    public void VariantsFindMirroredAndSwappedMaps()
    {
        // Red down-left in column 0, then blue down in column 3; each map plays one variant of it.
        PatternNote[] pattern = [Red(0, 6), Blue(3, 1)];
        var index = Index(
            [Expert(pattern)],
            [Expert(Red(3, 7), Blue(0, 1))], // Mirrored: columns flipped, down-left becomes down-right.
            [Expert(Blue(0, 6), Red(3, 1))], // Colours swapped.
            [Expert(Blue(3, 7), Red(0, 1))]); // Both.

        Assert.Equal([(Hash(1), 1)], Maps(PatternSearch.Search(index, pattern, new SearchOptions(), NoVotes)));
        Assert.Equal([Hash(1), Hash(2)], PatternSearch.Search(index, pattern, new SearchOptions { Mirror = true }, NoVotes).Select(m => m.LevelHash).Order());
        Assert.Equal([Hash(1), Hash(3)], PatternSearch.Search(index, pattern, new SearchOptions { SwapColours = true }, NoVotes).Select(m => m.LevelHash).Order());
        Assert.Equal(4, PatternSearch.Search(index, pattern, new SearchOptions { Mirror = true, SwapColours = true }, NoVotes).Count);
    }

    [Fact]
    public void SymmetricPatternIsNotCountedTwice()
    {
        // Mirrored, a red-blue double in columns 1 and 2 pointing down is itself with colours swapped.
        PatternNote[] pattern = [Red(1, 1), Blue(2, 1, withPrevious: true)];
        var index = Index([Expert(Red(1, 1), Blue(2, 1, withPrevious: true))]);

        Assert.Equal([(Hash(1), 1)], Maps(PatternSearch.Search(index, pattern, new SearchOptions { Mirror = true, SwapColours = true }, NoVotes)));
    }

    [Fact]
    public void LooseMatchIsCountedOnceWhenVariantsMatchToo()
    {
        // A bomb wall holds a bomb in column 0 and its mirror in column 3.
        PatternNote[] wall = [.. Enumerable.Range(0, 4).Select(x => new PatternNote(NoteKind.Bomb, x, 0, 0, withPrevious: x > 0))];
        PatternNote[] pattern = [new(NoteKind.Bomb, 0, 0, 0, false)];
        var index = Index([Expert(wall)]);

        Assert.Equal([(Hash(1), 1)], Maps(PatternSearch.Search(index, pattern, new SearchOptions { Mirror = true }, NoVotes)));
        Assert.Empty(PatternSearch.Search(index, pattern, new SearchOptions { Exact = true, Mirror = true }, NoVotes));
    }

    [Fact]
    public void FiltersKeepOnlyChosenDifficulties()
    {
        PatternNote[] pattern = [Red(0, 1), Blue(3, 1)];
        var index = Index(
            [(Characteristic.Standard, Difficulty.Expert, pattern), (Characteristic.OneSaber, Difficulty.Expert, pattern), (Characteristic.Standard, Difficulty.Hard, [.. pattern, .. pattern])],
            [(Characteristic.Lawless, Difficulty.ExpertPlus, pattern)]);

        var all = PatternSearch.Search(index, pattern, new SearchOptions(), NoVotes);
        var standard = PatternSearch.Search(index, pattern, new SearchOptions { Characteristics = [Characteristic.Standard] }, NoVotes);
        var expertPlus = PatternSearch.Search(index, pattern, new SearchOptions { Difficulties = [Difficulty.ExpertPlus] }, NoVotes);

        Assert.Equal([(Hash(1), 4), (Hash(2), 1)], Maps(all));
        Assert.Equal(
            [(Characteristic.Standard, Difficulty.Expert, 1), (Characteristic.OneSaber, Difficulty.Expert, 1), (Characteristic.Standard, Difficulty.Hard, 2)],
            all[0].Difficulties.Select(d => (d.Characteristic, d.Difficulty, d.Hits)));
        Assert.Equal([(Hash(1), 3)], Maps(standard));
        Assert.Equal([(Hash(2), 1)], Maps(expertPlus));
    }

    [Fact]
    public void RankedByVotesThenUnknownMapsByHits()
    {
        PatternNote[] pattern = [Red(0, 1)];
        PatternNote[] Times(int n) => [.. Enumerable.Repeat(Red(0, 1), n)];
        var index = Index([Expert(Times(1))], [Expert(Times(5))], [Expert(Times(2))], [Expert(Times(3))], [Expert(Times(4))]);
        var votes = new Dictionary<string, Votes>
        {
            [Hash(1)] = new(950, 50),
            [Hash(2)] = new(3, 0), // Few votes: below a well-liked map despite 100%.
            [Hash(3)] = new(0, 0), // Published without votes: with the unknown maps.
        };

        var ranked = PatternSearch.Search(index, pattern, new SearchOptions(), h => votes.TryGetValue(h, out var v) ? v : null);

        Assert.Equal([Hash(1), Hash(2), Hash(5), Hash(4), Hash(3)], ranked.Select(m => m.LevelHash));
        Assert.Equal([true, true, false, false, false], ranked.Select(m => m.Rating.HasValue));
    }

    // Votes and scores of real maps from BeatSaver's API.
    [Theory]
    [InlineData(10u, 1u, 0.7835)]
    [InlineData(5u, 0u, 0.7732)]
    [InlineData(2u, 1u, 0.5732)]
    [InlineData(0u, 8u, 0.1811)]
    [InlineData(6664u, 33u, 0.9921)]
    public void RatingIsBeatSaversScore(uint up, uint down, double score) =>
        Assert.Equal(score, PatternSearch.Rating(new Votes(up, down))!.Value, 4);

    [Fact]
    public void NoVotesIsNoRating() => Assert.Null(PatternSearch.Rating(new Votes(0, 0)));

    [Fact]
    public void DecompileUndoesCompile()
    {
        PatternNote[] pattern = [Red(0, 6), Blue(3, 1, withPrevious: true), new(NoteKind.Bomb, 2, 1, 0, false), Blue(1, 8)];
        var tokens = PatternCompiler.Compile(pattern);

        Assert.Equal(tokens, PatternCompiler.Compile(PatternCompiler.Decompile(tokens)));
        Assert.Throws<ArgumentException>(() => PatternCompiler.Decompile([Tokenizer.OffGrid]));
    }
}
