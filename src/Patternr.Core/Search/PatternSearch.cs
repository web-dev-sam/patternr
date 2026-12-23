using System;
using System.Collections.Generic;
using System.Linq;
using Patternr.Core.Index;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Search
{
    /// <summary>What a search looks for besides the pattern itself.</summary>
    public sealed class SearchOptions
    {
        /// <summary>Also find the pattern flipped left to right: columns and cut directions mirrored.</summary>
        public bool Mirror { get; set; }

        /// <summary>Also find the pattern with red and blue swapped.</summary>
        public bool SwapColours { get; set; }

        /// <summary>Only these characteristics; null for all.</summary>
        public IReadOnlyCollection<Characteristic>? Characteristics { get; set; }

        /// <summary>Only these difficulties; null for all.</summary>
        public IReadOnlyCollection<Difficulty>? Difficulties { get; set; }
    }

    /// <summary>Up- and downvotes of a published map.</summary>
    public readonly struct Votes
    {
        public Votes(uint up, uint down)
        {
            Up = up;
            Down = down;
        }

        public uint Up { get; }

        public uint Down { get; }
    }

    /// <summary>One difficulty of a matching map and how often it plays the pattern.</summary>
    public readonly struct DifficultyMatch
    {
        public DifficultyMatch(Characteristic characteristic, Difficulty difficulty, int hits, float firstSeconds)
        {
            Characteristic = characteristic;
            Difficulty = difficulty;
            Hits = hits;
            FirstSeconds = firstSeconds;
        }

        public Characteristic Characteristic { get; }

        public Difficulty Difficulty { get; }

        public int Hits { get; }

        /// <summary>Seconds into the song at which the pattern first starts in this difficulty.</summary>
        public float FirstSeconds { get; }
    }

    /// <summary>A map that plays the pattern.</summary>
    public sealed class MapMatch
    {
        public MapMatch(string levelHash, IReadOnlyList<DifficultyMatch> difficulties, double? rating)
        {
            LevelHash = levelHash;
            Difficulties = difficulties;
            Hits = difficulties.Sum(d => d.Hits);
            Rating = rating;
        }

        /// <summary>SongCore's hash of the level.</summary>
        public string LevelHash { get; }

        /// <summary>Its matching difficulties, in the order its info file lists them.</summary>
        public IReadOnlyList<DifficultyMatch> Difficulties { get; }

        /// <summary>Places that play the pattern, over all its matching difficulties.</summary>
        public int Hits { get; }

        /// <summary><see cref="PatternSearch.Rating"/> of its votes; null when it has none or they are unknown.</summary>
        public double? Rating { get; }
    }

    public static class PatternSearch
    {
        // Mirroring left to right swaps left and right in every direction: up, down and dot stay.
        private static readonly int[] MirroredDirections = [0, 1, 3, 2, 5, 4, 7, 6, 8];

        /// <summary>
        /// The maps that play <paramref name="pattern"/> (and its variants, if the options ask for
        /// them), most relevant first: maps with votes by <see cref="Rating"/>, then the rest, each by
        /// hits.
        /// </summary>
        /// <param name="votes">The votes of a level by hash, or null when unknown (a WIP, an unpublished map).</param>
        public static List<MapMatch> Search(PatternIndex index, IReadOnlyList<PatternNote> pattern, SearchOptions options, Func<string, Votes?> votes)
        {
            // Hits per difficulty over all variants. A position can't play two different variants, and
            // identical variants (a symmetric pattern) are searched once, so the counts just add up.
            var hits = new SortedDictionary<int, DifficultyHits>();
            foreach (var variant in Variants(pattern, options))
            {
                foreach (var h in index.Search(variant))
                {
                    hits[h.DifficultyIndex] = hits.TryGetValue(h.DifficultyIndex, out var previous)
                        ? new DifficultyHits(h.DifficultyIndex, h.MapIndex, h.LevelHash, h.Characteristic, h.Difficulty, previous.Count + h.Count, Math.Min(previous.FirstSeconds, h.FirstSeconds))
                        : h;
                }
            }

            // A map's difficulties are consecutive in the index.
            var maps = new List<MapMatch>();
            var difficulties = new List<DifficultyMatch>();
            DifficultyHits? current = null;
            foreach (var h in hits.Values)
            {
                if ((options.Characteristics is not null && !options.Characteristics.Contains(h.Characteristic))
                    || (options.Difficulties is not null && !options.Difficulties.Contains(h.Difficulty)))
                {
                    continue;
                }
                if (current is { } map && map.MapIndex != h.MapIndex)
                {
                    maps.Add(Match(map.LevelHash, difficulties, votes));
                    difficulties = new List<DifficultyMatch>();
                }
                difficulties.Add(new DifficultyMatch(h.Characteristic, h.Difficulty, h.Count, h.FirstSeconds));
                current = h;
            }
            if (current is { } last)
            {
                maps.Add(Match(last.LevelHash, difficulties, votes));
            }

            maps.Sort((a, b) =>
            {
                if (a.Rating.HasValue != b.Rating.HasValue)
                {
                    return a.Rating.HasValue ? -1 : 1;
                }
                var order = (b.Rating ?? 0).CompareTo(a.Rating ?? 0);
                return order != 0 ? order : b.Hits.CompareTo(a.Hits);
            });
            return maps;
        }

        /// <summary>
        /// BeatSaver's rating, 0 to 1, as its site shows it (times 100): the share of upvotes, pulled
        /// towards one half the fewer votes there are. Null without votes.
        /// </summary>
        public static double? Rating(Votes votes)
        {
            double total = votes.Up + (double)votes.Down;
            if (total == 0)
            {
                return null;
            }
            // BeatSaver's VoteApi (beatmaps-io/beatsaver-main, src/jvmMain/kotlin/io/beatmaps/api/vote.kt).
            var share = votes.Up / total;
            return share - (share - 0.5) * Math.Pow(2, -Math.Log(total / 2 + 1, 3));
        }

        /// <summary>The compiled pattern and the variants the options ask for, without duplicates.</summary>
        internal static List<byte[]> Variants(IReadOnlyList<PatternNote> pattern, SearchOptions options)
        {
            var variants = new List<byte[]> { PatternCompiler.Compile(pattern) };
            void Add(Func<PatternNote, PatternNote> change)
            {
                var tokens = PatternCompiler.Compile(pattern.Select(change).ToList());
                if (!variants.Any(v => v.SequenceEqual(tokens)))
                {
                    variants.Add(tokens);
                }
            }
            if (options.Mirror)
            {
                Add(Mirror);
            }
            if (options.SwapColours)
            {
                Add(SwapColour);
            }
            if (options.Mirror && options.SwapColours)
            {
                Add(n => SwapColour(Mirror(n)));
            }
            return variants;
        }

        private static PatternNote Mirror(PatternNote n) =>
            new(n.Kind, 3 - n.X, n.Y, n.Direction is >= 0 and <= 8 ? MirroredDirections[n.Direction] : n.Direction, n.WithPrevious);

        private static PatternNote SwapColour(PatternNote n) => n.Kind switch
        {
            NoteKind.Red => new PatternNote(NoteKind.Blue, n.X, n.Y, n.Direction, n.WithPrevious),
            NoteKind.Blue => new PatternNote(NoteKind.Red, n.X, n.Y, n.Direction, n.WithPrevious),
            _ => n,
        };

        private static MapMatch Match(string levelHash, List<DifficultyMatch> difficulties, Func<string, Votes?> votes) =>
            new(levelHash, difficulties, votes(levelHash) is { } v ? Rating(v) : null);
    }
}
