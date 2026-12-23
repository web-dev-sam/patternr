using Patternr.Core.Index;
using Patternr.Core.Library;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

public class TokenCacheTests : IDisposable
{
    private readonly TempDirectory _root = new();

    public void Dispose() => _root.Dispose();

    private static string Hash(int number) => PatternIndexTests.Hash(number);

    /// <summary>
    /// A level with one Standard/Expert difficulty: blue notes (direction, column) a beat apart, so
    /// each is its own group. Info.dat is capitalised to exercise the case-insensitive lookup.
    /// </summary>
    private InstalledLevel Level(int hash, string name, params (int Direction, int X)[] notes)
    {
        var folder = Path.Combine(_root.Path, "levels", name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.dat"), """
            {"_version":"2.1.0","_beatsPerMinute":120,"_difficultyBeatmapSets":[{"_beatmapCharacteristicName":"Standard",
             "_difficultyBeatmaps":[{"_difficulty":"Expert","_beatmapFilename":"ExpertStandard.dat"}]}]}
            """);
        var colorNotes = string.Join(",", notes.Select((n, i) => $$"""{"b":{{i + 1}},"x":{{n.X}},"y":0,"c":1,"d":{{n.Direction}}}"""));
        File.WriteAllText(Path.Combine(folder, "ExpertStandard.dat"), $$"""{"version":"3.3.0","colorNotes":[{{colorNotes}}]}""");
        return new InstalledLevel(Hash(hash), folder);
    }

    private static PatternNote[] Pattern(params (int Direction, int X)[] notes) =>
        [.. notes.Select(n => new PatternNote(NoteKind.Blue, n.X, 0, n.Direction, withPrevious: false))];

    /// <summary>The level hashes an index of the cache finds the pattern in.</summary>
    private string[] Search(TokenCache cache, params PatternNote[] pattern)
    {
        var directory = Path.Combine(_root.Path, "index-" + Guid.NewGuid().ToString("N"));
        cache.WriteIndex(directory);
        SuffixArrayBuilder.Build(directory);
        using var index = PatternIndex.Open(directory);
        return [.. index.Search([PatternCompiler.Compile(pattern)], exact: true).Select(h => h.LevelHash)];
    }

    [Fact]
    public void SecondRunParsesNothing()
    {
        var broken = Path.Combine(_root.Path, "levels", "broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "info.dat"), "{ not json");
        InstalledLevel[] levels = [Level(1, "a", (1, 0), (1, 1)), Level(2, "b", (0, 2)), new(Hash(3), broken)];
        var path = Path.Combine(_root.Path, "tokens.cache");
        var cache = TokenCache.Empty();

        var first = cache.Update(levels);
        cache.Save(path);
        var loaded = TokenCache.Load(path);
        var second = loaded.Update(levels);

        Assert.Equal((3, 0, 0), (first.Parsed, first.Kept, first.Removed));
        Assert.Single(first.Problems, p => p.StartsWith("broken/info.dat: "));
        Assert.Equal((0, 3, 0), (second.Parsed, second.Kept, second.Removed));
        Assert.Empty(second.Problems);
        Assert.Equal([Hash(1)], Search(loaded, Pattern((1, 0), (1, 1))));
    }

    [Fact]
    public void ChangedHashIsReparsed()
    {
        var a = Level(1, "a", (1, 0));
        var cache = TokenCache.Empty();
        cache.Update([a, Level(2, "b", (0, 2))]);

        // The mapper edits b: new files, so SongCore gives it a new hash.
        var update = cache.Update([a, Level(3, "b", (4, 3))]);

        Assert.Equal((1, 1, 1), (update.Parsed, update.Kept, update.Removed));
        Assert.Empty(Search(cache, Pattern((0, 2))));
        Assert.Equal([Hash(3)], Search(cache, Pattern((4, 3))));
    }

    [Fact]
    public void RemovedLevelLeavesSearchResults()
    {
        var a = Level(1, "a", (1, 0), (0, 3));
        var b = Level(2, "b", (1, 0), (0, 3), (8, 1));
        var cache = TokenCache.Empty();
        cache.Update([a, b]);
        Assert.Equal([Hash(1), Hash(2)], Search(cache, Pattern((1, 0), (0, 3))));

        var update = cache.Update([b]);

        Assert.Equal((0, 1, 1), (update.Parsed, update.Kept, update.Removed));
        Assert.Equal([Hash(2)], Search(cache, Pattern((1, 0), (0, 3))));
    }

    [Fact]
    public void CacheOfAnotherVersionOrDamagedIsDiscarded()
    {
        InstalledLevel[] levels = [Level(1, "a", (1, 0))];
        var path = Path.Combine(_root.Path, "tokens.cache");
        var cache = TokenCache.Empty();
        cache.Update(levels);
        cache.Save(path);
        var bytes = File.ReadAllBytes(path);

        BitConverter.GetBytes(TokenCache.FormatVersion + 1).CopyTo(bytes, 4);
        File.WriteAllBytes(path, bytes);
        var otherVersion = TokenCache.Load(path);
        File.WriteAllBytes(path, bytes[..^3]);
        var damaged = TokenCache.Load(path);

        Assert.Equal(1, otherVersion.Update(levels).Parsed);
        Assert.Equal(0, damaged.Count);
    }

    /// <summary>
    /// In the game a newer level list cancels a running update; the next update then has nothing
    /// left to do, but the cancelled one's changes still need saving.
    /// </summary>
    [Fact]
    public void CancelledUpdateLeavesChangesToSave()
    {
        var path = Path.Combine(_root.Path, "tokens.cache");
        var cache = TokenCache.Empty();
        cache.Update([Level(1, "a", (1, 0))]);
        cache.Save(path);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.False(cache.HasUnsavedChanges);
        Assert.ThrowsAny<OperationCanceledException>(() => cache.Update([Level(2, "b", (0, 2))], cancellation: cancelled.Token));
        Assert.True(cache.HasUnsavedChanges); // a is gone.
        cache.Save(path);
        Assert.False(cache.HasUnsavedChanges);
        Assert.Equal(0, TokenCache.Load(path).Count);
    }

    [Fact]
    public void FingerprintFollowsTheSearchableLevels()
    {
        var broken = Path.Combine(_root.Path, "levels", "broken");
        Directory.CreateDirectory(broken);
        var a = Level(1, "a", (1, 0));
        var b = Level(2, "b", (0, 2));
        var one = TokenCache.Empty();
        var other = TokenCache.Empty();

        one.Update([a, b]);
        other.Update([b, a]);
        var both = one.Fingerprint();
        other.Update([b, a, new InstalledLevel(Hash(3), broken)]); // Unreadable: not in the index.
        var withBroken = other.Fingerprint();
        one.Update([a]);

        Assert.Equal(both, withBroken);
        Assert.NotEqual(both, one.Fingerprint());
        Assert.Matches("^[0-9A-F]{40}$", both);
    }

    [CustomLevelsFact]
    public void SecondRunOverTheLocalLibraryParsesNothing()
    {
        InstalledLevel[] levels = [.. CustomLevels.Corpus.Select((m, i) => new InstalledLevel(Hash(i + 1), m.Folder))];
        var path = Path.Combine(_root.Path, "tokens.cache");
        var cache = TokenCache.Empty();

        var first = cache.Update(levels);
        cache.Save(path);
        var loaded = TokenCache.Load(path);
        var second = loaded.Update(levels);
        var directory = Path.Combine(_root.Path, "index");
        loaded.WriteIndex(directory);
        SuffixArrayBuilder.Build(directory);
        using var index = PatternIndex.Open(directory);

        Assert.Equal((levels.Length, 0), (first.Parsed, first.Kept));
        Assert.Empty(first.Problems);
        Assert.Equal((0, levels.Length, 0), (second.Parsed, second.Kept, second.Removed));
        Assert.Equal(CustomLevels.Corpus.Sum(m => m.Difficulties.Count), index.DifficultyCount);
    }
}
