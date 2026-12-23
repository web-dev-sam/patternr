using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Patternr.Core.Maps
{
    /// <summary>What Patternr reads from a difficulty file.</summary>
    public sealed class DifficultyFile
    {
        public DifficultyFile(int formatMajor, List<Note> notes, IReadOnlyList<BpmChange> bpmChanges)
        {
            FormatMajor = formatMajor;
            Notes = notes;
            BpmChanges = bpmChanges;
        }

        /// <summary>2, 3 or 4: the format the game reads the file as.</summary>
        public int FormatMajor { get; }

        /// <summary>Colour notes and bombs in file order, colour notes before bombs for v3/v4; not sorted.</summary>
        public List<Note> Notes { get; }

        /// <summary>
        /// Tempo changes of a v2 or v3 file, sorted by beat (<see cref="BpmTimeline.FromBpmChanges"/>);
        /// a v4 file's tempo is in the level's audio data file instead.
        /// </summary>
        public IReadOnlyList<BpmChange> BpmChanges { get; }
    }

    /// <summary>
    /// Reads the colour notes and bombs of a difficulty file in format v2 (<c>_notes</c>), v3
    /// (<c>colorNotes</c>, <c>bombNotes</c>) or v4 (the same arrays indexing <c>colorNotesData</c>,
    /// <c>bombNotesData</c>), choosing the format the way the game with SongCore does.
    /// </summary>
    /// <remarks>
    /// Chains (v3 <c>burstSliders</c>, v4 <c>chains</c>) add no notes: the game turns the colour note at
    /// the chain's head into the chain head, so the head is already a colour note. Arcs, walls and
    /// lighting are skipped unparsed, without allocating (see <see cref="JsonScanner"/>); v2 events are
    /// read only for their tempo changes.
    /// </remarks>
    public static class DifficultyReader
    {
        /// <summary>Reads every note and tempo change from UTF-8 JSON; the caller keeps ownership of <paramref name="stream"/>.</summary>
        /// <exception cref="InvalidDataException">The file is not JSON with the shape of a difficulty file.</exception>
        public static DifficultyFile Read(Stream stream)
        {
            var json = new JsonScanner(stream);
            json.Expect('{');

            // The version decides how the arrays are read, and it need not come first, so every array
            // any format could use is kept until the end of the object.
            string? version = null;
            List<RawNote>? v2Notes = null, colorNotes = null, bombNotes = null, colorNotesData = null, bombNotesData = null;
            List<RawEvent>? v2Events = null, bpmEvents = null;
            for (var first = true; json.NextProperty(ref first);)
            {
                // SongCore takes the first of the two in the text, the game alone prefers `_version`.
                if (json.KeyIs("version") || json.KeyIs("_version"))
                {
                    var value = json.ReadString();
                    version ??= value;
                }
                else if (json.KeyIs("_notes"))
                {
                    v2Notes = ReadArray(json);
                }
                else if (json.KeyIs("colorNotes"))
                {
                    colorNotes = ReadArray(json);
                }
                else if (json.KeyIs("bombNotes"))
                {
                    bombNotes = ReadArray(json);
                }
                else if (json.KeyIs("colorNotesData"))
                {
                    colorNotesData = ReadArray(json);
                }
                else if (json.KeyIs("bombNotesData"))
                {
                    bombNotesData = ReadArray(json);
                }
                else if (json.KeyIs("_events"))
                {
                    v2Events = ReadEvents(json, defaultType: 0);
                }
                else if (json.KeyIs("bpmEvents"))
                {
                    bpmEvents = ReadEvents(json, defaultType: 100);
                }
                else
                {
                    json.SkipValue();
                }
            }

            var major = Math.Max(2, FormatVersion.Major(version));
            if (major < 3)
            {
                return new DifficultyFile(major, FromV2(v2Notes), V2BpmChanges(v2Events, FormatVersion.Before(version, 2, 5)));
            }
            return new DifficultyFile(major, ColorNotesAndBombs(major, colorNotes, bombNotes, colorNotesData, bombNotesData), major < 4 ? Sorted(bpmEvents) : []);
        }

        private static List<Note> ColorNotesAndBombs(int major, List<RawNote>? colorNotes, List<RawNote>? bombNotes, List<RawNote>? colorNotesData, List<RawNote>? bombNotesData)
        {
            var notes = new List<Note>((colorNotes?.Count ?? 0) + (bombNotes?.Count ?? 0));
            if (major < 4)
            {
                AddColorNotes(notes, colorNotes, null);
                AddBombs(notes, bombNotes, null);
            }
            else
            {
                AddColorNotes(notes, colorNotes, colorNotesData ?? []);
                AddBombs(notes, bombNotes, bombNotesData ?? []);
            }
            return notes;
        }

        /// <summary>
        /// Events of type 100, and before format 2.5 also of type 10, which the game converts to
        /// type 100; back then the tempo was the integer value, unless 0.
        /// </summary>
        private static List<BpmChange> V2BpmChanges(List<RawEvent>? events, bool beforeV2_5)
        {
            if (events is null)
            {
                return [];
            }
            var changes = events.Where(e => e.Type == 100 || (beforeV2_5 && e.Type == 10))
                .Select(e => new RawEvent { Beat = e.Beat, Type = 100, Bpm = beforeV2_5 && e.Value != 0 ? e.Value : e.Bpm })
                .ToList();
            return Sorted(changes);
        }

        private static List<BpmChange> Sorted(List<RawEvent>? events) =>
            events is null ? [] : events.OrderBy(e => e.Beat).Select(e => new BpmChange(e.Beat, e.Bpm)).ToList();

        /// <summary>
        /// The tempo-relevant fields of v2 <c>_events</c> and v3 <c>bpmEvents</c>. Only v2 events of
        /// types 10 and 100 are kept: lighting files hold tens of thousands of events.
        /// </summary>
        private static List<RawEvent>? ReadEvents(JsonScanner json, int defaultType)
        {
            if (json.PeekToken() != '[')
            {
                // Tempo is a side matter: anything but an array means no changes, not an unreadable file.
                json.SkipValue();
                return null;
            }
            json.Expect('[');
            var events = new List<RawEvent>();
            for (var first = true; json.NextElement(ref first);)
            {
                var e = new RawEvent { Type = defaultType };
                json.Expect('{');
                for (var firstProperty = true; json.NextProperty(ref firstProperty);)
                {
                    if (json.KeyIs("b") || json.KeyIs("_time"))
                    {
                        e.Beat = (float)json.ReadNumber();
                    }
                    else if (json.KeyIs("m") || json.KeyIs("_floatValue"))
                    {
                        e.Bpm = (float)json.ReadNumber();
                    }
                    else if (json.KeyIs("_type"))
                    {
                        e.Type = ReadInt(json);
                    }
                    else if (json.KeyIs("_value"))
                    {
                        e.Value = ReadInt(json);
                    }
                    else
                    {
                        json.SkipValue();
                    }
                }
                if (e.Type is 10 or 100)
                {
                    events.Add(e);
                }
            }
            return events;
        }

        private static List<Note> FromV2(List<RawNote>? raw)
        {
            if (raw is null)
            {
                return [];
            }
            var notes = new List<Note>(raw.Count);
            foreach (var n in raw)
            {
                // Type 2 (unused ghost notes) and unknown types are dropped by the game; fake notes
                // are Noodle decoration that can't be hit (v3 keeps them in separate arrays).
                var kind = n.Type switch
                {
                    0 => NoteKind.Red,
                    1 => NoteKind.Blue,
                    3 => NoteKind.Bomb,
                    _ => (NoteKind?)null,
                };
                if (kind is { } k && !n.Fake)
                {
                    var direction = k == NoteKind.Bomb ? 0 : n.Direction;
                    notes.Add(new Note(n.Beat, k, n.X, n.Y, direction, 0, n.CustomPlacement));
                }
            }
            return notes;
        }

        /// <summary><paramref name="data"/> is null for v3, where the note objects carry their own data.</summary>
        private static void AddColorNotes(List<Note> notes, List<RawNote>? raw, List<RawNote>? data)
        {
            if (raw is null)
            {
                return;
            }
            foreach (var n in raw)
            {
                var d = data is null ? n : At(data, n.Index, "colorNotesData");
                // Colours other than 0 and 1 load as colour "None", which no saber can cut.
                if (d.Type is 0 or 1)
                {
                    notes.Add(new Note(n.Beat, (NoteKind)d.Type, d.X, d.Y, d.Direction, d.AngleOffset, d.CustomPlacement));
                }
            }
        }

        private static void AddBombs(List<Note> notes, List<RawNote>? raw, List<RawNote>? data)
        {
            if (raw is null)
            {
                return;
            }
            foreach (var n in raw)
            {
                var d = data is null ? n : At(data, n.Index, "bombNotesData");
                notes.Add(new Note(n.Beat, NoteKind.Bomb, d.X, d.Y, 0, 0, d.CustomPlacement));
            }
        }

        private static RawNote At(List<RawNote> data, int index, string array) =>
            (uint)index < (uint)data.Count
                ? data[index]
                : throw new InvalidDataException($"Note refers to {array}[{index}], which has {data.Count} entries.");

        private static List<RawNote>? ReadArray(JsonScanner json)
        {
            if (json.TryNull())
            {
                return null;
            }
            json.Expect('[');
            var items = new List<RawNote>();
            for (var first = true; json.NextElement(ref first);)
            {
                items.Add(ReadObject(json));
            }
            return items;
        }

        /// <summary>
        /// One element of any note array. v2 and v3/v4 field names never collide, so one reader serves
        /// all of them. Missing fields are 0, as editors omit zero values.
        /// </summary>
        private static RawNote ReadObject(JsonScanner json)
        {
            var n = default(RawNote);
            json.Expect('{');
            for (var first = true; json.NextProperty(ref first);)
            {
                if (json.KeyLength == 1)
                {
                    switch (json.KeyByte(0))
                    {
                        case (byte)'b':
                            n.Beat = (float)json.ReadNumber();
                            break;
                        case (byte)'x':
                            n.X = ReadInt(json);
                            break;
                        case (byte)'y':
                            n.Y = ReadInt(json);
                            break;
                        case (byte)'c':
                            n.Type = ReadInt(json);
                            break;
                        case (byte)'d':
                            n.Direction = ReadInt(json);
                            break;
                        case (byte)'a':
                            n.AngleOffset = ReadInt(json);
                            break;
                        case (byte)'i':
                            n.Index = ReadInt(json);
                            break;
                        default:
                            json.SkipValue();
                            break;
                    }
                }
                else if (json.KeyIs("_time"))
                {
                    n.Beat = (float)json.ReadNumber();
                }
                else if (json.KeyIs("_lineIndex"))
                {
                    n.X = ReadInt(json);
                }
                else if (json.KeyIs("_lineLayer"))
                {
                    n.Y = ReadInt(json);
                }
                else if (json.KeyIs("_type"))
                {
                    n.Type = ReadInt(json);
                }
                else if (json.KeyIs("_cutDirection"))
                {
                    n.Direction = ReadInt(json);
                }
                else if (json.KeyIs("customData") || json.KeyIs("_customData"))
                {
                    ReadCustomData(json, ref n);
                }
                else
                {
                    json.SkipValue();
                }
            }
            return n;
        }

        private static void ReadCustomData(JsonScanner json, ref RawNote n)
        {
            if (json.PeekToken() != '{')
            {
                json.SkipValue();
                return;
            }
            json.Expect('{');
            for (var first = true; json.NextProperty(ref first);)
            {
                if (json.KeyIs("coordinates") || json.KeyIs("_position") || json.KeyIs("_cutDirection"))
                {
                    if (!json.TryNull())
                    {
                        n.CustomPlacement = true;
                        json.SkipValue();
                    }
                }
                else if (json.KeyIs("_fake"))
                {
                    n.Fake = json.ReadBoolean();
                }
                else
                {
                    json.SkipValue();
                }
            }
        }

        // Integer fields read leniently: a fractional value truncates instead of failing the file.
        private static int ReadInt(JsonScanner json) => (int)json.ReadNumber();

        private struct RawEvent
        {
            public float Beat, Bpm;
            public int Type, Value;
        }

        private struct RawNote
        {
            public float Beat;
            public int X, Y, Type, Direction, AngleOffset, Index;
            public bool CustomPlacement, Fake;
        }
    }
}
