using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

public class PatternCompilerTests
{
    private static PatternNote Red(int x, int y, int direction, bool withPrevious = false) => new(NoteKind.Red, x, y, direction, withPrevious);

    private static PatternNote Blue(int x, int y, int direction, bool withPrevious = false) => new(NoteKind.Blue, x, y, direction, withPrevious);

    private static byte Token(NoteKind kind, int x, int y, int direction) => Tokenizer.Encode(new Note(0, kind, x, y, direction, 0, false));

    [Fact]
    public void FlagsFormGroupsInAnyOrder()
    {
        var red = Token(NoteKind.Red, 1, 0, 1);
        var blue = Token(NoteKind.Blue, 2, 0, 1);
        var bomb = Token(NoteKind.Bomb, 3, 2, 0);
        var tail = Token(NoteKind.Red, 0, 2, 8);

        // The first note's flag has nothing to join.
        var pattern = PatternCompiler.Compile([
            Blue(2, 0, 1, withPrevious: true), Red(1, 0, 1, withPrevious: true),
            new PatternNote(NoteKind.Bomb, 3, 2, 5, withPrevious: false),
            Red(0, 2, 8), Red(1, 0, 1, withPrevious: true)]);

        Assert.Equal([red, Tokenizer.Join, blue, bomb, red, Tokenizer.Join, tail], pattern);
        Assert.Equal(
            pattern,
            PatternCompiler.Compile([
                Red(1, 0, 1), Blue(2, 0, 1, withPrevious: true),
                new PatternNote(NoteKind.Bomb, 3, 2, 0, withPrevious: false),
                Red(1, 0, 1), Red(0, 2, 8, withPrevious: true)]));
    }

    /// <summary>
    /// A whole difficulty entered as a pattern, the way a player would copy it: notes in beat order,
    /// each group's notes in reverse, "with previous" set as the map plays them.
    /// </summary>
    [CustomLevelsTheory]
    [InlineData("9e68", "ExpertPlusStandard.dat")] // v2.0.0
    [InlineData("2713c", "ExpertPlusLawless.dat")] // v2.2.0
    [InlineData("37d4b", "ExpertPlusStandard.dat")] // v3.3.0
    [InlineData("4ea31", "ExpertPlusLawless.dat")] // v4.1.0, bombs
    public void PatternCopiedFromAMapMatchesIt(string key, string fileName)
    {
        var folder = CustomLevels.MapFolder(key);
        var file = CustomLevels.ReadDifficulty(folder, fileName);
        var timeline = CustomLevels.Timeline(folder, CustomLevels.ReadInfo(folder), file);
        var notes = file.Notes;

        // The groups a player sees: the same moment, or the same colour within one swing.
        var groups = new List<List<Note>>();
        foreach (var note in notes.OrderBy(n => n.Beat))
        {
            var last = groups.LastOrDefault();
            if (last is not null && (note.Beat - last[^1].Beat < Tokenizer.SameMomentBeats
                || (note.Kind != NoteKind.Bomb && last.Any(n => n.Kind == note.Kind && timeline.Seconds(note.Beat) - timeline.Seconds(n.Beat) <= Tokenizer.SliderSeconds))))
            {
                last.Add(note);
            }
            else
            {
                groups.Add([note]);
            }
        }
        var pattern = groups
            .SelectMany(g => g.AsEnumerable().Reverse().Select((n, i) => new PatternNote(n.Kind, n.X, n.Y, n.Direction, withPrevious: i > 0)))
            .ToList();
        var text = new List<byte>();
        Tokenizer.Tokenize(notes, timeline, text);

        // Stacks and sliders, where the order inside a group differs from the map's.
        Assert.Contains(groups, g => g.Count(n => n.Kind == NoteKind.Red) > 1);
        Assert.Equal(text, [.. PatternCompiler.Compile(pattern), Tokenizer.End]);
    }
}
