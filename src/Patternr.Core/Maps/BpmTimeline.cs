using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Patternr.Core.Maps
{
    /// <summary>A tempo change in a difficulty file: from <see cref="Beat"/> on, <see cref="Bpm"/> beats per minute.</summary>
    public readonly struct BpmChange
    {
        public BpmChange(float beat, float bpm)
        {
            Beat = beat;
            Bpm = bpm;
        }

        public float Beat { get; }

        public float Bpm { get; }
    }

    /// <summary>
    /// Converts beats to seconds into the song the way the game does (<c>BpmTimeProcessor</c>): a list
    /// of segments, each starting at a beat and a time and running at one tempo.
    /// </summary>
    public sealed class BpmTimeline
    {
        private readonly List<Segment> _segments;

        private BpmTimeline(List<Segment> segments) => _segments = segments;

        /// <summary>One tempo for the whole song.</summary>
        public static BpmTimeline Constant(float bpm) => new([new Segment(0, 0, bpm)]);

        /// <summary>
        /// The tempo of v2/v3 difficulties: the info file's BPM, changed by the file's BPM events. A
        /// positive change at beat 0 replaces the starting tempo.
        /// </summary>
        public static BpmTimeline FromBpmChanges(float startBpm, IReadOnlyList<BpmChange> changes)
        {
            var first = 0;
            if (changes.Count > 0 && changes[0].Beat == 0 && changes[0].Bpm > 0)
            {
                startBpm = changes[0].Bpm;
                first = 1;
            }
            var segments = new List<Segment> { new Segment(0, 0, startBpm) };
            for (var i = first; i < changes.Count; i++)
            {
                if (changes[i].Bpm <= 0)
                {
                    // The game would divide by it; a broken event is better left out.
                    continue;
                }
                var beat = changes[i].Beat;
                segments.Add(new Segment(segments[segments.Count - 1].Seconds(beat), beat, changes[i].Bpm));
            }
            return new BpmTimeline(segments);
        }

        /// <summary>
        /// The tempo of v4 difficulties, from the level's audio data file: regions of samples, each
        /// covering a span of beats. A file without regions keeps <paramref name="fallbackBpm"/>.
        /// </summary>
        /// <exception cref="InvalidDataException">The file is not an audio data file.</exception>
        public static BpmTimeline FromAudioData(TextReader text, float fallbackBpm)
        {
            try
            {
                var audio = JObject.Load(new JsonTextReader(text) { CloseInput = false });
                var frequency = (float)audio["songFrequency"]!;
                var segments = new List<Segment>();
                foreach (var region in (JArray?)audio["bpmData"] ?? [])
                {
                    var startSample = (int)region["si"]!;
                    var endSample = (int)region["ei"]!;
                    var startBeat = (float)region["sb"]!;
                    var endBeat = (float)region["eb"]!;
                    if (endSample > startSample && frequency > 0)
                    {
                        var seconds = (endSample - startSample) / frequency;
                        segments.Add(new Segment(startSample / frequency, startBeat, (endBeat - startBeat) / seconds * 60));
                    }
                }
                return segments.Count > 0 ? new BpmTimeline(segments) : Constant(fallbackBpm);
            }
            catch (Exception e) when (e is JsonException or InvalidCastException or ArgumentException or NullReferenceException)
            {
                throw new InvalidDataException($"Not an audio data file: {e.Message}", e);
            }
        }

        /// <summary>
        /// The tempo of one difficulty as the game uses it: v4 files take the level's audio data
        /// (<paramref name="audioData"/>, asked only for them), v2/v3 files their BPM events.
        /// </summary>
        public static BpmTimeline ForDifficulty(DifficultyFile file, float infoBpm, Func<BpmTimeline> audioData) =>
            file.FormatMajor >= 4 ? audioData() : FromBpmChanges(infoBpm, file.BpmChanges);

        /// <summary>Seconds from the song's start to <paramref name="beat"/>.</summary>
        public float Seconds(float beat)
        {
            // The last segment that starts before the beat, as the game picks it.
            int lo = 0, hi = _segments.Count - 1;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (_segments[mid].Beat < beat)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return _segments[lo].Seconds(beat);
        }

        private readonly struct Segment
        {
            public Segment(float startSeconds, float beat, float bpm)
            {
                StartSeconds = startSeconds;
                Beat = beat;
                Bpm = bpm;
            }

            public float StartSeconds { get; }

            public float Beat { get; }

            public float Bpm { get; }

            public float Seconds(float beat) => StartSeconds + (beat - Beat) / Bpm * 60;
        }
    }
}
