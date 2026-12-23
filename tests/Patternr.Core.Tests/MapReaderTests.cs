using System.Globalization;
using System.Text;
using Patternr.Core.Maps;

namespace Patternr.Core.Tests;

public class DifficultyReaderTests
{
    private static (float Beat, NoteKind Kind, int X, int Y, int Direction, int AngleOffset, bool Custom)[] Read(string json) =>
        DifficultyReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))).Notes
            .Select(n => (n.Beat, n.Kind, n.X, n.Y, n.Direction, n.AngleOffset, n.CustomPlacement))
            .ToArray();

    [Fact]
    public void V2()
    {
        var notes = Read("""
            {"_version":"2.2.0","_events":[{"_time":0,"_type":1,"_value":3}],"_notes":[
              {"_time":1.5,"_lineIndex":3,"_lineLayer":2,"_type":0,"_cutDirection":5},
              {"_time":2,"_lineIndex":1,"_lineLayer":0,"_type":1,"_cutDirection":8},
              {"_time":3,"_lineIndex":2,"_lineLayer":1,"_type":3,"_cutDirection":1},
              {"_time":4,"_lineIndex":0,"_lineLayer":0,"_type":2,"_cutDirection":0},
              {"_time":5,"_lineIndex":0,"_lineLayer":0,"_type":0,"_cutDirection":0,"_customData":{"_fake":true}},
              {"_time":6,"_lineIndex":0,"_lineLayer":0,"_type":1,"_cutDirection":0,"_customData":{"_position":[-0.5,1]}},
              {"_time":7,"_lineIndex":1500,"_lineLayer":-1000,"_type":0,"_cutDirection":1180}
            ]}
            """);

        Assert.Equal(
            [
                (1.5f, NoteKind.Red, 3, 2, 5, 0, false),
                (2f, NoteKind.Blue, 1, 0, 8, 0, false),
                (3f, NoteKind.Bomb, 2, 1, 0, 0, false),
                (6f, NoteKind.Blue, 0, 0, 0, 0, true),
                (7f, NoteKind.Red, 1500, -1000, 1180, 0, false),
            ],
            notes);
    }

    [Fact]
    public void V3()
    {
        var notes = Read("""
            {"version":"3.3.0","colorNotes":[
              {"b":1.25,"x":2,"y":1,"c":1,"d":3,"a":15},
              {"b":2},
              {"b":3,"c":2},
              {"b":4,"x":1,"c":0,"d":1,"customData":{"coordinates":[0,0]}}
            ],"bombNotes":[{"b":5,"x":3,"y":2}],
            "burstSliders":[{"b":1.25,"x":2,"y":1,"c":1,"d":3,"tb":1.5,"tx":2,"ty":0,"sc":4,"s":1}]}
            """);

        Assert.Equal(
            [
                (1.25f, NoteKind.Blue, 2, 1, 3, 15, false),
                (2f, NoteKind.Red, 0, 0, 0, 0, false),
                (4f, NoteKind.Red, 1, 0, 1, 0, true),
                (5f, NoteKind.Bomb, 3, 2, 0, 0, false),
            ],
            notes);
    }

    [Fact]
    public void V4()
    {
        var notes = Read("""
            {"version":"4.1.0",
             "colorNotes":[{"b":2,"r":0,"i":1},{"b":3,"i":0},{"b":4,"i":1}],
             "colorNotesData":[{"x":1,"y":2,"c":0,"d":4,"a":-10},{"x":3,"c":1,"d":1}],
             "bombNotes":[{"b":5,"i":0}],"bombNotesData":[{"x":2,"y":1}],
             "chains":[{"hb":2,"tb":2.5,"i":1,"ci":0}],"chainsData":[{"tx":3,"ty":2,"c":4,"s":1}]}
            """);

        Assert.Equal(
            [
                (2f, NoteKind.Blue, 3, 0, 1, 0, false),
                (3f, NoteKind.Red, 1, 2, 4, -10, false),
                (4f, NoteKind.Blue, 3, 0, 1, 0, false),
                (5f, NoteKind.Bomb, 2, 1, 0, 0, false),
            ],
            notes);
    }

    [Fact]
    public void V4IndexOutOfRangeFails() =>
        Assert.Throws<InvalidDataException>(() => Read("""{"version":"4.0.0","colorNotes":[{"b":1,"i":1}],"colorNotesData":[{}]}"""));

    /// <summary>The scanner's own number parser against .NET's, on numbers written every way editors write them.</summary>
    [Fact]
    public void NumbersReadLikeDoubleParse()
    {
        var random = new Random(7);
        var texts = new List<string> { "0", "-0", "1", "17", "0.5", "-0.25", "1e3", "1E+3", "2.5e-7", "1234567890123456789012", "0.1234567890123456789", "3." + new string('3', 80) };
        for (var i = 0; i < 20000; i++)
        {
            var value = (random.NextDouble() - 0.2) * Math.Pow(10, random.Next(-8, 8));
            texts.Add(value.ToString((i % 5) switch { 0 => "R", 1 => "F3", 2 => "E5", 3 => "0.###############", _ => "F0" }, CultureInfo.InvariantCulture));
        }

        var notes = Read($$"""{"version":"3.0.0","colorNotes":[{{string.Join(",", texts.Select(t => $$"""{"b":{{t}}}"""))}}]}""");

        Assert.Equal(texts.Select(t => (float)double.Parse(t, CultureInfo.InvariantCulture)), notes.Select(n => n.Beat));
    }

    [Fact]
    public void SkippedValuesCanHoldAnything()
    {
        var notes = Read("\uFEFF" + """
            {
              "_events" : [ {"s": "}]\"{[", "n": [[1, [2]], {"a": {"b": null}}], "t": true, "u": "\u00e9\\"} ],
              "_version":"2.6.0", "_notes":[
                {"_time":1,"_lineIndex":2,"_lineLayer":1,"_type":1,"_cutDirection":3,"_customData":{"_color":[1,0,0],"_position":null},},
              ],
              "_obstacles": [], "x": -1.5e3, "y": false
            }
            """);

        Assert.Equal([(1f, NoteKind.Blue, 2, 1, 3, 0, false)], notes);
    }

    [Fact]
    public void ValuesAcrossReadBufferBoundaries()
    {
        // Pad so that the notes cross the 64 KiB read buffer at every offset of a few bytes.
        for (var padding = 65500; padding < 65560; padding++)
        {
            var notes = Read($$"""{"_padding":"{{new string('e', padding)}}","version":"3.0.0","colorNotes":[{"b":12.375,"x":3,"y":2,"c":1,"d":7,"a":-45}]}""");

            Assert.Equal([(12.375f, NoteKind.Blue, 3, 2, 7, -45, false)], notes);
        }
    }

    [Theory]
    [InlineData("""{"version":"3.0.0","colorNotes":[{"b":1""")]
    [InlineData("""[{"b":1}]""")]
    [InlineData("""{"version":"3.0.0","colorNotes":[{"b":"soon"}]}""")]
    [InlineData("""{"version":"3.0.0" "colorNotes":[]}""")]
    public void MalformedFilesFail(string json) => Assert.Throws<InvalidDataException>(() => Read(json));

    // SongCore reads the first version in the text; files saved by converters carry both.
    [Theory]
    [InlineData("""{"version":"3.2.0","_version":"2.2.0","_notes":[{"_type":0}],"colorNotes":[{"b":1},{"b":2}]}""", 2)]
    [InlineData("""{"_version":"2.2.0","version":"3.2.0","_notes":[{"_type":0}],"colorNotes":[{"b":1},{"b":2}]}""", 1)]
    [InlineData("""{"colorNotes":[{"b":1},{"b":2}],"_notes":[{"_type":0}],"version":"3.0.0"}""", 2)]
    [InlineData("""{"colorNotes":[{"b":1},{"b":2}],"_notes":[{"_type":0}]}""", 1)]
    public void FirstVersionInTheTextPicksTheFormat(string json, int count) => Assert.Equal(count, Read(json).Length);
}

public class MapInfoTests
{
    private static MapInfo Read(string json) => MapInfo.Read(new StringReader(json));

    private static (string, string, string)[] Difficulties(MapInfo info) =>
        info.Difficulties.Select(d => (d.Characteristic, d.Difficulty, d.FileName)).ToArray();

    [Fact]
    public void V2()
    {
        var info = Read("""
            {"_version":"2.1.0","_songName":"x","_beatsPerMinute":174.5,"_difficultyBeatmapSets":[
              {"_beatmapCharacteristicName":"Standard","_difficultyBeatmaps":[
                {"_difficulty":"Expert","_difficultyRank":7,"_beatmapFilename":"ExpertStandard.dat"},
                {"_difficulty":"ExpertPlus","_difficultyRank":9,"_beatmapFilename":"ExpertPlusStandard.dat"}]},
              {"_beatmapCharacteristicName":"OneSaber","_difficultyBeatmaps":[
                {"_difficulty":"Hard","_difficultyRank":5,"_beatmapFilename":"HardOneSaber.dat"}]}]}
            """);

        Assert.Equal(174.5f, info.Bpm);
        Assert.Equal(
            [("Standard", "Expert", "ExpertStandard.dat"), ("Standard", "ExpertPlus", "ExpertPlusStandard.dat"), ("OneSaber", "Hard", "HardOneSaber.dat")],
            Difficulties(info));
    }

    [Fact]
    public void V4()
    {
        var info = Read("""
            {"version":"4.0.1","song":{"title":"x"},"audio":{"songFilename":"song.ogg","bpm":132,"audioDataFilename":"BPMInfo.dat"},
             "difficultyBeatmaps":[
               {"characteristic":"Standard","difficulty":"Easy","beatmapDataFilename":"EasyStandard.dat","lightshowDataFilename":"Lightshow.dat"},
               {"characteristic":"Lawless","difficulty":"ExpertPlus","beatmapDataFilename":"ExpertPlusLawless.dat"}]}
            """);

        Assert.Equal(132f, info.Bpm);
        Assert.Equal([("Standard", "Easy", "EasyStandard.dat"), ("Lawless", "ExpertPlus", "ExpertPlusLawless.dat")], Difficulties(info));
    }
}
