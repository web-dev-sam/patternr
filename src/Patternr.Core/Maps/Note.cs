namespace Patternr.Core.Maps
{
    public enum NoteKind : byte
    {
        Red = 0,
        Blue = 1,
        Bomb = 2,
    }

    /// <summary>
    /// A colour note or bomb as the difficulty file states it. Values are not clamped: Mapping
    /// Extensions maps put columns, rows and directions outside 0..3, 0..2 and 0..8.
    /// </summary>
    public readonly struct Note
    {
        public Note(float beat, NoteKind kind, int x, int y, int direction, int angleOffset, bool customPlacement)
        {
            Beat = beat;
            Kind = kind;
            X = x;
            Y = y;
            Direction = direction;
            AngleOffset = angleOffset;
            CustomPlacement = customPlacement;
        }

        /// <summary>Single precision, as the game keeps it.</summary>
        public float Beat { get; }

        public NoteKind Kind { get; }

        /// <summary>Column, 0..3 left to right on the standard grid.</summary>
        public int X { get; }

        /// <summary>Row, 0..2 bottom to top on the standard grid.</summary>
        public int Y { get; }

        /// <summary>Cut direction, 0..8 (8 = dot) on the standard grid. 0 for bombs.</summary>
        public int Direction { get; }

        /// <summary>v3/v4 angle offset in degrees; 0 for v2 and bombs.</summary>
        public int AngleOffset { get; }

        /// <summary>
        /// Noodle Extensions places or turns the note itself: v2 <c>_customData._position</c> or
        /// <c>_cutDirection</c>, v3 <c>customData.coordinates</c>.
        /// </summary>
        public bool CustomPlacement { get; }

        public override string ToString() =>
            $"{Beat} {Kind} x{X} y{Y} d{Direction}{(AngleOffset != 0 ? $" a{AngleOffset}" : "")}{(CustomPlacement ? " custom" : "")}";
    }
}
