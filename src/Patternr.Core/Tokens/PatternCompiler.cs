using System;
using System.Collections.Generic;
using Patternr.Core.Maps;

namespace Patternr.Core.Tokens
{
    /// <summary>A note as the pattern editor places it. Its place in the pattern stands in for its beat.</summary>
    public readonly struct PatternNote
    {
        public PatternNote(NoteKind kind, int x, int y, int direction, bool withPrevious)
        {
            Kind = kind;
            X = x;
            Y = y;
            Direction = direction;
            WithPrevious = withPrevious;
        }

        public NoteKind Kind { get; }

        /// <summary>Column, 0..3.</summary>
        public int X { get; }

        /// <summary>Row, 0..2.</summary>
        public int Y { get; }

        /// <summary>Cut direction, 0..8 (8 = dot); ignored for bombs.</summary>
        public int Direction { get; }

        /// <summary>
        /// Played together with the previous note: at the same moment, or in the same swing (slider,
        /// stack, window). Ignored on the first note.
        /// </summary>
        public bool WithPrevious { get; }
    }

    public static class PatternCompiler
    {
        /// <summary>
        /// The tokens a map's text holds wherever it plays <paramref name="pattern"/>: the groups the
        /// <see cref="PatternNote.WithPrevious"/> flags form, each sorted as <see cref="Tokenizer"/> sorts
        /// a map's groups. No <see cref="Tokenizer.End"/>.
        /// </summary>
        public static byte[] Compile(IReadOnlyList<PatternNote> pattern)
        {
            var output = new List<byte>(pattern.Count * 2);
            var group = new List<byte>();
            for (var i = 0; i < pattern.Count; i++)
            {
                var note = pattern[i];
                if (i > 0 && !note.WithPrevious)
                {
                    Tokenizer.Emit(group, output);
                }
                group.Add(Tokenizer.Encode(new Note(0, note.Kind, note.X, note.Y, note.Direction, 0, false)));
            }
            Tokenizer.Emit(group, output);
            return output.ToArray();
        }

        /// <summary>
        /// The pattern notes that compile to <paramref name="tokens"/>, up to an <see cref="Tokenizer.End"/>:
        /// a stretch of a map's text as the editor would enter it.
        /// </summary>
        /// <exception cref="ArgumentException">An off-grid note, which the editor can't place.</exception>
        public static List<PatternNote> Decompile(IReadOnlyList<byte> tokens)
        {
            var notes = new List<PatternNote>();
            var withPrevious = false;
            foreach (var token in tokens)
            {
                if (token == Tokenizer.End)
                {
                    break;
                }
                if (token == Tokenizer.Join)
                {
                    withPrevious = true;
                    continue;
                }
                if (token < Tokenizer.Bomb)
                {
                    notes.Add(new PatternNote((NoteKind)(token / 108), token / 3 % 4, token % 3, token / 12 % 9, withPrevious));
                }
                else if (token < Tokenizer.OffGrid)
                {
                    var cell = token - Tokenizer.Bomb;
                    notes.Add(new PatternNote(NoteKind.Bomb, cell / 3, cell % 3, 0, withPrevious));
                }
                else
                {
                    throw new ArgumentException($"Token {token} has no pattern note.", nameof(tokens));
                }
                withPrevious = false;
            }
            return notes;
        }
    }
}
