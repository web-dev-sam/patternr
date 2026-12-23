using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Library
{
    /// <summary>A pattern the player named and saved: its steps in order, each the notes played together.</summary>
    public sealed class SavedPattern
    {
        public SavedPattern(string name, IReadOnlyList<IReadOnlyList<PatternNote>> steps)
        {
            Name = name;
            Steps = steps;
        }

        public string Name { get; }

        /// <summary>The notes of each step; their <see cref="PatternNote.WithPrevious"/> is not used.</summary>
        public IReadOnlyList<IReadOnlyList<PatternNote>> Steps { get; }
    }

    /// <summary>
    /// The player's named patterns, in a JSON file that stays readable and editable:
    /// <c>{"patterns":[{"name":"jumps","steps":[[{"note":"Red","x":1,"y":0,"direction":1}, …], …]}]}</c>.
    /// Names are unique without regard to case; the list is kept sorted by name.
    /// </summary>
    public sealed class SavedPatterns
    {
        private readonly List<SavedPattern> _patterns;

        private SavedPatterns(List<SavedPattern> patterns) => _patterns = patterns;

        public IReadOnlyList<SavedPattern> All => _patterns;

        public static SavedPatterns Empty() => new(new List<SavedPattern>());

        /// <summary>The patterns saved at <paramref name="path"/>; none when the file doesn't exist.</summary>
        /// <exception cref="InvalidDataException">The file is not a patterns file.</exception>
        public static SavedPatterns Load(string path)
        {
            if (!File.Exists(path))
            {
                return Empty();
            }
            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                var patterns = new List<SavedPattern>();
                foreach (var pattern in (JArray?)root["patterns"] ?? [])
                {
                    var steps = ((JArray)pattern["steps"]!)
                        .Select(step => (IReadOnlyList<PatternNote>)((JArray)step).Select(ReadNote).ToList())
                        .ToList();
                    patterns.Add(new SavedPattern((string)pattern["name"]!, steps));
                }
                var saved = Empty();
                foreach (var pattern in patterns)
                {
                    saved.Put(pattern);
                }
                return saved;
            }
            catch (Exception e) when (e is JsonException or InvalidCastException or ArgumentException or NullReferenceException)
            {
                throw new InvalidDataException($"{path} is not a patterns file: {e.Message}", e);
            }
        }

        public SavedPattern? Find(string name) => _patterns.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Adds the pattern, or replaces the one with its name.</summary>
        public void Put(SavedPattern pattern)
        {
            Remove(pattern.Name);
            var at = _patterns.FindIndex(p => string.Compare(p.Name, pattern.Name, StringComparison.OrdinalIgnoreCase) > 0);
            _patterns.Insert(at < 0 ? _patterns.Count : at, pattern);
        }

        public bool Remove(string name) => _patterns.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

        /// <summary>Writes the file next to <paramref name="path"/>, then replaces it.</summary>
        public void Save(string path)
        {
            var root = new JObject
            {
                ["patterns"] = new JArray(_patterns.Select(p => new JObject
                {
                    ["name"] = p.Name,
                    ["steps"] = new JArray(p.Steps.Select(step => new JArray(step.Select(WriteNote)))),
                })),
            };
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, root.ToString(Formatting.Indented));
            File.Delete(path);
            File.Move(temporary, path);
        }

        private static JObject WriteNote(PatternNote note)
        {
            var json = new JObject { ["note"] = note.Kind.ToString(), ["x"] = note.X, ["y"] = note.Y };
            if (note.Kind != NoteKind.Bomb)
            {
                json["direction"] = note.Direction;
            }
            return json;
        }

        private static PatternNote ReadNote(JToken json)
        {
            var kind = (NoteKind)Enum.Parse(typeof(NoteKind), (string)json["note"]!);
            var x = (int)json["x"]!;
            var y = (int)json["y"]!;
            var direction = kind == NoteKind.Bomb ? 0 : (int)json["direction"]!;
            if (x is < 0 or > 3 || y is < 0 or > 2 || direction is < 0 or > 8 || !Enum.IsDefined(typeof(NoteKind), kind))
            {
                throw new ArgumentException($"Note off the grid: {json.ToString(Formatting.None)}");
            }
            return new PatternNote(kind, x, y, direction, withPrevious: false);
        }
    }
}
