using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Patternr.Core.Maps
{
    /// <summary>A map's <c>info.dat</c>, v2 or v4: its tempo and the difficulty files it lists.</summary>
    public sealed class MapInfo
    {
        private MapInfo(float bpm, string? audioDataFileName, IReadOnlyList<DifficultyInfo> difficulties)
        {
            Bpm = bpm;
            AudioDataFileName = audioDataFileName;
            Difficulties = difficulties;
        }

        /// <summary>The map's starting tempo; difficulties can change it with BPM events.</summary>
        public float Bpm { get; }

        /// <summary>v4 only: the file with the tempo of v4 difficulties (<see cref="BpmTimeline.FromAudioData"/>).</summary>
        public string? AudioDataFileName { get; }

        public IReadOnlyList<DifficultyInfo> Difficulties { get; }

        /// <summary>Reads an <c>info.dat</c>; the caller keeps ownership of <paramref name="text"/>.</summary>
        /// <exception cref="JsonException">The file is not valid JSON.</exception>
        /// <exception cref="InvalidDataException">The JSON does not have the shape of an info file.</exception>
        public static MapInfo Read(TextReader text)
        {
            using var json = new JsonTextReader(text) { CloseInput = false, DateParseHandling = DateParseHandling.None };
            if (JToken.ReadFrom(json) is not JObject info)
            {
                throw new InvalidDataException("An info file must be a JSON object.");
            }

            // As for difficulty files, the first version property in the text counts (SongCore).
            string? version = null;
            foreach (var property in info.Properties())
            {
                if (property.Name is "version" or "_version")
                {
                    version = property.Value is JValue { Type: JTokenType.String } value ? (string?)value : null;
                    break;
                }
            }

            var difficulties = new List<DifficultyInfo>();
            if (FormatVersion.Major(version) < 4)
            {
                foreach (var set in Array(info, "_difficultyBeatmapSets"))
                {
                    var characteristic = Text(set, "_beatmapCharacteristicName");
                    foreach (var difficulty in Array(set, "_difficultyBeatmaps"))
                    {
                        difficulties.Add(new DifficultyInfo(characteristic, Text(difficulty, "_difficulty"), Text(difficulty, "_beatmapFilename")));
                    }
                }
                return new MapInfo(Number(info, "_beatsPerMinute"), null, difficulties);
            }

            foreach (var difficulty in Array(info, "difficultyBeatmaps"))
            {
                difficulties.Add(new DifficultyInfo(Text(difficulty, "characteristic"), Text(difficulty, "difficulty"), Text(difficulty, "beatmapDataFilename")));
            }
            var audio = info["audio"] as JObject;
            return new MapInfo(
                audio is null ? 0 : Number(audio, "bpm"),
                audio?["audioDataFilename"] is JValue { Type: JTokenType.String } file ? (string?)file : null,
                difficulties);
        }

        private static IEnumerable<JObject> Array(JToken parent, string name)
        {
            if (parent[name] is not JArray items)
            {
                yield break;
            }
            foreach (var item in items)
            {
                yield return item as JObject ?? throw new InvalidDataException($"Expected an object at {item.Path}.");
            }
        }

        private static string Text(JToken parent, string name) =>
            parent[name] is JValue { Type: JTokenType.String } value
                ? (string)value!
                : throw new InvalidDataException($"Missing text {name} at {parent.Path}.");

        private static float Number(JToken parent, string name) =>
            parent[name] is JValue { Type: JTokenType.Integer or JTokenType.Float } value ? (float)value : 0;
    }

    /// <summary>One difficulty an info file lists, for example Standard / ExpertPlus in <c>ExpertPlusStandard.dat</c>.</summary>
    public sealed class DifficultyInfo
    {
        public DifficultyInfo(string characteristic, string difficulty, string fileName)
        {
            Characteristic = characteristic;
            Difficulty = difficulty;
            FileName = fileName;
        }

        /// <summary>Standard, OneSaber, NoArrows, 360Degree, 90Degree, Lawless, Lightshow, Legacy or a mod's own.</summary>
        public string Characteristic { get; }

        /// <summary>Easy, Normal, Hard, Expert or ExpertPlus.</summary>
        public string Difficulty { get; }

        /// <summary>The difficulty file, relative to the map's folder.</summary>
        public string FileName { get; }
    }
}
