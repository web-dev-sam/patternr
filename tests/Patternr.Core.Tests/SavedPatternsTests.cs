using Patternr.Core.Library;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

public class SavedPatternsTests : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private string FilePath => Path.Combine(_directory.Path, "patterns.json");

    private static IReadOnlyList<IReadOnlyList<PatternNote>> Jumps() =>
    [
        [new PatternNote(NoteKind.Red, 1, 0, 1, false), new PatternNote(NoteKind.Blue, 2, 0, 1, false)],
        [new PatternNote(NoteKind.Red, 1, 2, 0, false), new PatternNote(NoteKind.Blue, 2, 2, 0, false)],
        [new PatternNote(NoteKind.Bomb, 3, 1, 0, false)],
    ];

    private static object Shape(SavedPattern pattern) =>
        (pattern.Name, string.Join(" | ", pattern.Steps.Select(s => string.Join(",", s.Select(n => $"{n.Kind}{n.X}{n.Y}{n.Direction}")))));

    [Fact]
    public void SavedPatternsLoadAsSaved()
    {
        var saved = SavedPatterns.Empty();
        saved.Put(new SavedPattern("jumps", Jumps()));
        saved.Put(new SavedPattern("Bombs", [[new PatternNote(NoteKind.Bomb, 0, 0, 0, false)]]));

        saved.Save(FilePath);
        var loaded = SavedPatterns.Load(FilePath);

        Assert.Equal(saved.All.Select(Shape), loaded.All.Select(Shape));
        Assert.Equal(["Bombs", "jumps"], loaded.All.Select(p => p.Name)); // Sorted, case aside.
    }

    [Fact]
    public void SavingUnderAnExistingNameReplacesIt()
    {
        var saved = SavedPatterns.Empty();
        saved.Put(new SavedPattern("jumps", Jumps()));

        saved.Put(new SavedPattern("Jumps", [.. Jumps().Take(1)]));

        Assert.Equal([("Jumps", 1)], saved.All.Select(p => (p.Name, p.Steps.Count)));
        Assert.True(saved.Remove("JUMPS"));
        Assert.Empty(saved.All);
    }

    [Fact]
    public void MissingFileIsEmptyAndDamagedFileFails()
    {
        Assert.Empty(SavedPatterns.Load(FilePath).All);

        Directory.CreateDirectory(_directory.Path);
        File.WriteAllText(FilePath, """{"patterns":[{"name":"x","steps":[[{"note":"Red","x":7,"y":0,"direction":1}]]}]}""");
        Assert.Throws<InvalidDataException>(() => SavedPatterns.Load(FilePath));
        File.WriteAllText(FilePath, "not json");
        Assert.Throws<InvalidDataException>(() => SavedPatterns.Load(FilePath));
    }
}
