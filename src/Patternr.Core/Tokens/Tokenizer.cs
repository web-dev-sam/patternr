using System.Collections.Generic;
using Patternr.Core.Maps;

namespace Patternr.Core.Tokens
{
    /// <summary>
    /// Turns a difficulty's notes into its token text: one byte per note in the order they are played,
    /// with <see cref="Join"/> between notes of one group and <see cref="End"/> last. Timing is dropped,
    /// so the same notes at half-beat or quarter-beat spacing give the same text.
    /// </summary>
    /// <remarks>
    /// A group is notes played together: notes at the same moment (doubles, stacks, bomb walls), and
    /// same-colour notes in one swing (sliders, windows), at most <see cref="SliderSeconds"/> apart.
    /// A group is a set, its tokens sorted, so neither the mapper's nor the pattern editor's order
    /// inside it matters. That costs a slider its head-to-tail order; its arrow head still tells most
    /// sliders apart.
    /// </remarks>
    public static class Tokenizer
    {
        /// <summary>First bomb token; a bomb is <c>Bomb + x * 3 + y</c>.</summary>
        public const byte Bomb = 216;

        /// <summary>A note or bomb off the 4×3 grid, turned past the 9 directions, or placed by Noodle.</summary>
        public const byte OffGrid = 228;

        /// <summary>The next note belongs to the previous note's group.</summary>
        public const byte Join = 229;

        /// <summary>End of a difficulty. Above every other token, so comparisons stop there.</summary>
        public const byte End = 230;

        /// <summary>Notes closer than this many beats are at the same moment.</summary>
        public const float SameMomentBeats = 1f / 96;

        /// <summary>Same-colour notes at most this far apart are one swing (open decision 3).</summary>
        public const float SliderSeconds = 0.070f;

        /// <summary>The token of one note, ignoring its group.</summary>
        public static byte Encode(Note note)
        {
            if (note.CustomPlacement || note.X is < 0 or > 3 || note.Y is < 0 or > 2)
            {
                return OffGrid;
            }
            if (note.Kind == NoteKind.Bomb)
            {
                return (byte)(Bomb + note.X * 3 + note.Y);
            }
            if (note.Direction is < 0 or > 8)
            {
                return OffGrid;
            }
            return (byte)(((((int)note.Kind * 9) + note.Direction) * 4 + note.X) * 3 + note.Y);
        }

        /// <summary>
        /// Appends the text of one difficulty, <see cref="End"/> included, to <paramref name="output"/>,
        /// and to <paramref name="times"/> for each token the seconds into the song at which its group
        /// starts (0 for <see cref="End"/>). Sorts <paramref name="notes"/> by beat in place.
        /// </summary>
        /// <param name="timeline">The difficulty's tempo: the slider rule is in seconds.</param>
        public static void Tokenize(List<Note> notes, BpmTimeline timeline, List<byte> output, List<float>? times = null)
        {
            // Ties need no order: notes on one beat end up in one group, which gets sorted.
            notes.Sort((a, b) => a.Beat.CompareTo(b.Beat));

            var group = new List<byte>();
            var groupStart = 0f;
            // Seconds of the group's latest red and blue note, for the slider rule.
            float lastRed = float.NegativeInfinity, lastBlue = float.NegativeInfinity;
            for (var i = 0; i < notes.Count; i++)
            {
                var note = notes[i];
                var seconds = timeline.Seconds(note.Beat);
                if (i == 0)
                {
                    groupStart = seconds;
                }
                else if (note.Beat - notes[i - 1].Beat >= SameMomentBeats)
                {
                    var sameColour = note.Kind switch
                    {
                        NoteKind.Red => lastRed,
                        NoteKind.Blue => lastBlue,
                        _ => float.NegativeInfinity,
                    };
                    if (seconds - sameColour > SliderSeconds)
                    {
                        Emit(group, output, times, groupStart);
                        groupStart = seconds;
                        lastRed = lastBlue = float.NegativeInfinity;
                    }
                }
                group.Add(Encode(note));
                if (note.Kind == NoteKind.Red)
                {
                    lastRed = seconds;
                }
                else if (note.Kind == NoteKind.Blue)
                {
                    lastBlue = seconds;
                }
            }
            Emit(group, output, times, groupStart);
            output.Add(End);
            times?.Add(0);
        }

        /// <summary>
        /// Sorts one group's tokens, appends them joined by <see cref="Join"/>, and empties the group.
        /// The sort makes a group a set: its text never depends on the order of its notes.
        /// </summary>
        internal static void Emit(List<byte> group, List<byte> output, List<float>? times = null, float seconds = 0)
        {
            group.Sort();
            for (var i = 0; i < group.Count; i++)
            {
                if (i > 0)
                {
                    output.Add(Join);
                    times?.Add(seconds);
                }
                output.Add(group[i]);
                times?.Add(seconds);
            }
            group.Clear();
        }
    }
}
