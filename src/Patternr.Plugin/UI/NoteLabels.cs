using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.UI
{
    /// <summary>How notes look in the editor's text: coloured arrows, as TextMeshPro rich text.</summary>
    internal static class NoteLabels
    {
        // Cut directions 0..8: up, down, left, right, up-left, up-right, down-left, down-right, dot.
        private static readonly string[] Arrows = ["↑", "↓", "←", "→", "↖", "↗", "↙", "↘", "•"];

        public static string Colour(NoteKind kind) => kind switch
        {
            NoteKind.Red => "#FF5A5A",
            NoteKind.Blue => "#5A9BFF",
            _ => "#C8C8C8",
        };

        public static string Arrow(int direction) => Arrows[direction];

        /// <summary>The note's symbol in its colour: an arrow or dot, or a ring for a bomb.</summary>
        public static string Symbol(NoteKind kind, int direction) =>
            $"<color={Colour(kind)}>{(kind == NoteKind.Bomb ? "◯" : Arrow(direction))}</color>";

        public static string Symbol(PatternNote note) => Symbol(note.Kind, note.Direction);

        public static string Name(NoteKind kind) => kind switch
        {
            NoteKind.Red => "Red",
            NoteKind.Blue => "Blue",
            _ => "Bomb",
        };

        public static string Name(Characteristic characteristic) => characteristic switch
        {
            Characteristic.OneSaber => "One Saber",
            Characteristic.NoArrows => "No Arrows",
            Characteristic.Degree360 => "360°",
            Characteristic.Degree90 => "90°",
            _ => characteristic.ToString(),
        };

        public static string Name(Difficulty difficulty) => difficulty == Difficulty.ExpertPlus ? "Expert+" : difficulty.ToString();
    }
}
