using Patternr.Core.Maps;

namespace Patternr.Core.Tests;

public class CustomLevelsTests
{
    [CustomLevelsFact]
    public void EveryMapParses()
    {
        var failures = CustomLevels.Corpus
            .SelectMany(m => m.Error is not null
                ? new[] { $"{Path.GetFileName(m.Folder)}/info.dat: {m.Error}" }
                : m.Difficulties.Where(d => d.Error is not null).Select(d => $"{Path.GetFileName(m.Folder)}/{d.Info.FileName}: {d.Error}"))
            .ToList();

        Assert.Empty(failures);
        Assert.NotEqual(0, CustomLevels.Corpus.Sum(m => m.Difficulties.Count));
    }

    // Counts from an independent reading of the JSON.
    [CustomLevelsTheory]
    [InlineData("10377", "ExpertStandard.dat", 469, 497, 0)] // v2.0.0
    [InlineData("17e36", "ExpertStandard.dat", 201, 203, 18)] // v2.0.0, 2 Noodle fake notes dropped
    [InlineData("1ea5b", "ExpertPlusStandard.dat", 361, 411, 40)] // v2.0.0, Mapping Extensions positions
    [InlineData("28f0c", "ExpertPlusStandard.dat", 1824, 1871, 4)] // v2.2.0, Noodle positions
    [InlineData("27d5b", "ExpertPlusStandard.dat", 489, 494, 94)] // v3.0.0, chains
    [InlineData("3723c", "EasyStandard.dat", 80, 81, 0)] // v3.3.0, zero-valued fields omitted
    [InlineData("35286", "NormalStandard.dat", 189, 188, 0)] // `version` 3.2.0 before `_version` 2.2.0
    [InlineData("443f3", "HardStandard.dat", 325, 312, 32)] // v4.1.0, chains
    public void NoteCounts(string key, string fileName, int red, int blue, int bombs)
    {
        var notes = CustomLevels.ReadNotes(CustomLevels.MapFolder(key), fileName);

        Assert.Equal(
            (red, blue, bombs),
            (notes.Count(n => n.Kind == NoteKind.Red), notes.Count(n => n.Kind == NoteKind.Blue), notes.Count(n => n.Kind == NoteKind.Bomb)));
    }

    /// <summary>
    /// The game's collector makes garbage expensive: reading must allocate for the notes it returns,
    /// not for the lighting it skips. The largest local file is mostly lighting.
    /// </summary>
    [CustomLevelsFact]
    public void ReadingAllocatesForNotesNotForJsonSize()
    {
        var largest = new DirectoryInfo(CustomLevels.Root).EnumerateFiles("*.dat", SearchOption.AllDirectories)
            .Where(f => !f.Name.Equals("info.dat", StringComparison.OrdinalIgnoreCase))
            .MaxBy(f => f.Length)!;
        CustomLevels.ReadNotes(largest.DirectoryName!, largest.Name); // The thread's read buffer.

        var before = GC.GetAllocatedBytesForCurrentThread();
        var notes = CustomLevels.ReadNotes(largest.DirectoryName!, largest.Name);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(largest.Length > 10_000_000, $"{largest.FullName} has {largest.Length} bytes");
        Assert.InRange(allocated, 0, 256 * notes.Count + 100_000);
    }

    [CustomLevelsFact]
    public void NoodleAndMappingExtensionsValuesAreKept()
    {
        var noodle = CustomLevels.ReadNotes(CustomLevels.MapFolder("28f0c"), "ExpertPlusStandard.dat");
        var mappingExtensions = CustomLevels.ReadNotes(CustomLevels.MapFolder("1ea5b"), "ExpertPlusStandard.dat");

        Assert.Equal(1911, noodle.Count(n => n.CustomPlacement));
        Assert.Contains(mappingExtensions, n => n.X is < 0 or > 3 || n.Y is < 0 or > 2);
    }
}
