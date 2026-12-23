using System.Reflection;
using Patternr.Core.Maps;

namespace Patternr.Core.Tests;

/// <summary>The game's custom maps (the <c>BeatSaberDir</c> build property), the tests' real material.</summary>
internal static class CustomLevels
{
    public static readonly string Root = typeof(CustomLevels).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "CustomLevels").Value!;

    public static bool Present => Directory.Exists(Root);

    public static IEnumerable<string> MapFolders() => Directory.EnumerateDirectories(Root).Order(StringComparer.Ordinal);

    /// <summary>The folder of the map with BeatSaver key <paramref name="key"/>, named "key (song - mapper)".</summary>
    public static string MapFolder(string key) =>
        Directory.EnumerateDirectories(Root, key + " (*").SingleOrDefault()
        ?? throw new DirectoryNotFoundException($"No map {key} in {Root}.");

    public static MapInfo ReadInfo(string mapFolder)
    {
        // Windows ignores case, so maps ship both Info.dat and info.dat.
        var path = Directory.EnumerateFiles(mapFolder)
            .Single(f => string.Equals(Path.GetFileName(f), "info.dat", StringComparison.OrdinalIgnoreCase));
        using var text = File.OpenText(path);
        return MapInfo.Read(text);
    }

    public static DifficultyFile ReadDifficulty(string mapFolder, string fileName)
    {
        using var stream = File.OpenRead(Path.Combine(mapFolder, fileName));
        return DifficultyReader.Read(stream);
    }

    public static List<Note> ReadNotes(string mapFolder, string fileName) => ReadDifficulty(mapFolder, fileName).Notes;

    /// <summary>A difficulty's tempo, as the game takes it.</summary>
    public static BpmTimeline Timeline(string mapFolder, MapInfo info, DifficultyFile file) =>
        BpmTimeline.ForDifficulty(file, info.Bpm, () =>
        {
            using var text = File.OpenText(Path.Combine(mapFolder, info.AudioDataFileName!));
            return BpmTimeline.FromAudioData(text, info.Bpm);
        });

    private static readonly Lazy<CorpusMap[]> _corpus = new(() =>
    {
        var folders = MapFolders().ToArray();
        var maps = new CorpusMap[folders.Length];
        // Parsing 1.5 GB of JSON is CPU-bound; every test that needs all maps shares one parse.
        Parallel.For(0, folders.Length, i => maps[i] = CorpusMap.Read(folders[i]));
        return maps;
    });

    /// <summary>Every map, parsed once per test run, in folder order. Read-only: tests share it.</summary>
    public static IReadOnlyList<CorpusMap> Corpus => _corpus.Value;
}

public sealed class CorpusMap
{
    private CorpusMap(string folder, MapInfo? info, IReadOnlyList<CorpusDifficulty> difficulties, string? error)
    {
        Folder = folder;
        Info = info;
        Difficulties = difficulties;
        Error = error;
    }

    public string Folder { get; }

    /// <summary>Null when <see cref="Error"/> is set.</summary>
    public MapInfo? Info { get; }

    public IReadOnlyList<CorpusDifficulty> Difficulties { get; }

    /// <summary>Why info.dat failed to read.</summary>
    public string? Error { get; }

    public static CorpusMap Read(string folder)
    {
        MapInfo info;
        try
        {
            info = CustomLevels.ReadInfo(folder);
        }
        catch (Exception e)
        {
            return new CorpusMap(folder, null, [], e.Message);
        }
        var difficulties = info.Difficulties.Select(d =>
        {
            try
            {
                var file = CustomLevels.ReadDifficulty(folder, d.FileName);
                return new CorpusDifficulty(d, [.. file.Notes], CustomLevels.Timeline(folder, info, file), null);
            }
            catch (Exception e)
            {
                return new CorpusDifficulty(d, [], BpmTimeline.Constant(info.Bpm), e.Message);
            }
        }).ToArray();
        return new CorpusMap(folder, info, difficulties, null);
    }
}

public sealed class CorpusDifficulty(DifficultyInfo info, Note[] notes, BpmTimeline timeline, string? error)
{
    public DifficultyInfo Info { get; } = info;

    /// <summary>Empty when <see cref="Error"/> is set. Copy before tokenizing, which sorts in place.</summary>
    public Note[] Notes { get; } = notes;

    public BpmTimeline Timeline { get; } = timeline;

    public string? Error { get; } = error;
}

public sealed class CustomLevelsFactAttribute : FactAttribute
{
    public CustomLevelsFactAttribute()
    {
        if (!CustomLevels.Present)
        {
            Skip = $"No maps at {CustomLevels.Root}";
        }
    }
}

public sealed class CustomLevelsTheoryAttribute : TheoryAttribute
{
    public CustomLevelsTheoryAttribute()
    {
        if (!CustomLevels.Present)
        {
            Skip = $"No maps at {CustomLevels.Root}";
        }
    }
}
