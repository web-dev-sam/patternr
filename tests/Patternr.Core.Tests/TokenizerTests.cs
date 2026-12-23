using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Tests;

public class TokenizerTests
{
    private const float Bpm = 120; // 70 ms = 0.14 beat

    private static Note Red(float beat, int x, int y, int direction) => new(beat, NoteKind.Red, x, y, direction, 0, false);

    private static Note Blue(float beat, int x, int y, int direction) => new(beat, NoteKind.Blue, x, y, direction, 0, false);

    private static Note Bomb(float beat, int x, int y) => new(beat, NoteKind.Bomb, x, y, 0, 0, false);

    private static byte[] Tokenize(params Note[] notes)
    {
        var output = new List<byte>();
        Tokenizer.Tokenize([.. notes], BpmTimeline.Constant(Bpm), output);
        return [.. output];
    }

    [Theory]
    [InlineData(NoteKind.Red, 0, 0, 0, 0)]
    [InlineData(NoteKind.Blue, 2, 0, 1, 126)]
    [InlineData(NoteKind.Blue, 3, 2, 8, 215)]
    [InlineData(NoteKind.Bomb, 0, 0, 0, 216)]
    [InlineData(NoteKind.Bomb, 3, 2, 0, 227)]
    public void Encode(NoteKind kind, int x, int y, int direction, byte token) =>
        Assert.Equal(token, Tokenizer.Encode(new Note(1, kind, x, y, direction, 0, false)));

    [Theory]
    [InlineData(NoteKind.Red, 4, 0, 1, false)]
    [InlineData(NoteKind.Blue, -1, 0, 1, false)]
    [InlineData(NoteKind.Red, 1, 3, 1, false)]
    [InlineData(NoteKind.Blue, 1500, -1000, 1, false)] // Mapping Extensions position
    [InlineData(NoteKind.Red, 1, 0, 9, false)]
    [InlineData(NoteKind.Red, 1, 0, 1180, false)] // Mapping Extensions angle
    [InlineData(NoteKind.Blue, 1, 0, 1, true)] // Noodle position
    [InlineData(NoteKind.Bomb, 4, 0, 0, false)]
    [InlineData(NoteKind.Bomb, 1, 1, 0, true)]
    public void OffGridNotesAre228(NoteKind kind, int x, int y, int direction, bool customPlacement) =>
        Assert.Equal(
            [Tokenizer.OffGrid, Tokenizer.End],
            Tokenize(new Note(1, kind, x, y, direction, 0, customPlacement)));

    [Fact]
    public void SpacingDoesNotMatter()
    {
        byte[] At(float spacing) => Tokenize(
            Red(4 + 0 * spacing, 1, 0, 1), Blue(4 + 0 * spacing, 2, 0, 1),
            Red(4 + 1 * spacing, 0, 1, 0),
            Blue(4 + 2 * spacing, 3, 1, 0),
            Red(4 + 3 * spacing, 1, 0, 1),
            Blue(4 + 4 * spacing, 2, 0, 1),
            Red(4 + 5 * spacing, 0, 2, 4),
            Blue(4 + 6 * spacing, 3, 2, 5),
            Bomb(4 + 7 * spacing, 1, 2));

        var halfBeats = At(0.5f);

        Assert.Equal(halfBeats, At(0.25f));
        Assert.Equal(9 + 1 + 1, halfBeats.Length); // 9 notes, the double's JOIN, END
    }

    [Fact]
    public void SimultaneousNotesHaveOneOrder()
    {
        var red = Red(1, 1, 0, 1);
        var blue = Blue(1, 2, 0, 1);

        Assert.Equal([Tokenizer.Encode(red), Tokenizer.Join, Tokenizer.Encode(blue), Tokenizer.End], Tokenize(red, blue));
        Assert.Equal(Tokenize(red, blue), Tokenize(blue, red));
        // A stack placed in either order, one note a hair later than the other.
        Assert.Equal(
            Tokenize(Red(1, 1, 0, 1), Red(1.004f, 1, 1, 1)),
            Tokenize(Red(1, 1, 1, 1), Red(1.004f, 1, 0, 1)));
    }

    [Fact]
    public void SliderIsOneGroup()
    {
        var head = Red(1, 1, 2, 1);
        var middle = Red(1 + 1f / 16, 1, 1, 8);
        var tail = Red(1 + 1f / 8, 1, 0, 8);
        byte[] sorted = [.. new[] { head, middle, tail }.Select(Tokenizer.Encode).Order()];

        Assert.Equal(
            [sorted[0], Tokenizer.Join, sorted[1], Tokenizer.Join, sorted[2], Tokenizer.End],
            Tokenize(tail, head, middle));
        // A quarter beat apart (125 ms) they are three swings, and a blue note just after a red is another hand.
        Assert.DoesNotContain(Tokenizer.Join, Tokenize(Red(1, 1, 2, 1), Red(1.25f, 1, 1, 1), Red(1.5f, 1, 0, 1)));
        Assert.DoesNotContain(Tokenizer.Join, Tokenize(Red(1, 1, 0, 1), Blue(1 + 1f / 16, 2, 0, 1)));
    }

    [Fact]
    public void BombBetweenNotesChangesTheText()
    {
        var red = Red(1, 1, 0, 1);
        var bomb = Bomb(1.5f, 2, 0);
        var blue = Blue(2, 2, 0, 1);

        Assert.Equal([Tokenizer.Encode(red), Tokenizer.Encode(blue), Tokenizer.End], Tokenize(red, blue));
        Assert.Equal([Tokenizer.Encode(red), Tokenizer.Encode(bomb), Tokenizer.Encode(blue), Tokenizer.End], Tokenize(red, bomb, blue));
    }
}
