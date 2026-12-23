using System.Text;
using Patternr.Core.Index;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

public class BpmTimelineTests
{
    private static DifficultyFile Read(string json) => DifficultyReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void ConstantTempo() => Assert.Equal(30f, BpmTimeline.Constant(120).Seconds(60));

    [Fact]
    public void TempoChanges()
    {
        // 120 BPM until beat 8 (4 s), then 60 BPM; a change to 0 BPM is left out.
        var timeline = BpmTimeline.FromBpmChanges(100, [new BpmChange(0, 120), new BpmChange(8, 60), new BpmChange(10, 0)]);

        Assert.Equal([2f, 4f, 6f, 8f], new[] { 4f, 8f, 10f, 12f }.Select(timeline.Seconds));
    }

    [Fact]
    public void AudioDataRegions()
    {
        // 48 kHz: 4 beats in the first 96000 samples (2 s, 120 BPM), then 2 beats in the next 2 s (60 BPM).
        var json = """{"version":"4.0.0","songFrequency":48000,"bpmData":[{"si":0,"ei":96000,"sb":0,"eb":4},{"si":96000,"ei":192000,"sb":4,"eb":6}]}""";
        var timeline = BpmTimeline.FromAudioData(new StringReader(json), 200);

        Assert.Equal([1f, 2f, 3f], new[] { 2f, 4f, 5f }.Select(timeline.Seconds));
        Assert.Equal(0.3, BpmTimeline.FromAudioData(new StringReader("""{"songFrequency":48000,"bpmData":[]}"""), 200).Seconds(1), 5);
    }

    [Fact]
    public void V2TempoEventsFromFormat2_5()
    {
        var file = Read("""
            {"_version":"2.6.0","_events":[
              {"_time":8,"_type":100,"_value":1,"_floatValue":60},
              {"_time":2,"_type":10,"_value":200,"_floatValue":1},
              {"_time":4,"_type":1,"_value":3,"_floatValue":1}
            ],"_notes":[]}
            """);

        Assert.Equal([(8f, 60f)], file.BpmChanges.Select(c => (c.Beat, c.Bpm)));
    }

    [Fact]
    public void V2TempoEventsBeforeFormat2_5()
    {
        // The game turns type 10 into tempo changes then, and reads the tempo from the integer value.
        var file = Read("""
            {"_version":"2.0.0","_events":[
              {"_time":8,"_type":100,"_value":90,"_floatValue":1},
              {"_time":2,"_type":10,"_value":0,"_floatValue":150}
            ],"_notes":[]}
            """);

        Assert.Equal([(2f, 150f), (8f, 90f)], file.BpmChanges.Select(c => (c.Beat, c.Bpm)));
    }

    [Fact]
    public void V3TempoEvents()
    {
        var file = Read("""{"version":"3.3.0","bpmEvents":[{"b":16,"m":90},{"m":128}],"colorNotes":[]}""");

        Assert.Equal(3, file.FormatMajor);
        Assert.Equal([(0f, 128f), (16f, 90f)], file.BpmChanges.Select(c => (c.Beat, c.Bpm)));
    }

    [Fact]
    public void TokensCarryTheirGroupStartTime()
    {
        // A double on beat 2, then a single on beat 12, where the tempo has halved: 120 BPM to beat 8.
        Note[] notes =
        [
            new(2, NoteKind.Red, 1, 0, 1, 0, false), new(2, NoteKind.Blue, 2, 0, 1, 0, false),
            new(12, NoteKind.Red, 1, 0, 0, 0, false),
        ];
        var tokens = new List<byte>();
        var times = new List<float>();

        Tokenizer.Tokenize([.. notes], BpmTimeline.FromBpmChanges(120, [new BpmChange(8, 60)]), tokens, times);

        Assert.Equal(tokens.Count, times.Count);
        Assert.Equal([1f, 1f, 1f, 8f, 0f], times); // red, JOIN, blue, red, END
    }

    [Fact]
    public void SearchReportsTheEarliestHit()
    {
        using var directory = new TempDirectory();
        Note Red(float beat) => new(beat, NoteKind.Red, 1, 0, 1, 0, false);
        using (var writer = new IndexWriter(directory.Path))
        {
            writer.AddMap(PatternIndexTests.Hash(1));
            var tokens = new List<byte>();
            var times = new List<float>();
            Tokenizer.Tokenize([Red(20), Red(6), Red(40)], BpmTimeline.Constant(60), tokens, times);
            writer.AddDifficulty(Characteristic.Standard, Difficulty.Expert, [.. tokens], [.. times]);
        }
        SuffixArrayBuilder.Build(directory.Path);
        using var index = PatternIndex.Open(directory.Path);

        var hits = index.Search([PatternCompiler.Compile([new PatternNote(NoteKind.Red, 1, 0, 1, false)])], exact: true).Single();

        Assert.Equal((3, 6f), (hits.Count, hits.FirstSeconds));
    }
}
