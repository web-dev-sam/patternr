using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Patternr.Core.Index;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Library
{
    /// <summary>A level SongCore has loaded.</summary>
    public readonly struct InstalledLevel
    {
        public InstalledLevel(string hash, string folder)
        {
            Hash = hash;
            Folder = folder;
        }

        /// <summary>SongCore's level hash (<see cref="LevelHash"/>).</summary>
        public string Hash { get; }

        /// <summary>The folder holding its info.dat.</summary>
        public string Folder { get; }
    }

    /// <summary>What <see cref="TokenCache.Update"/> did.</summary>
    public sealed class CacheUpdate
    {
        public CacheUpdate(int parsed, int kept, int removed, IReadOnlyList<string> problems)
        {
            Parsed = parsed;
            Kept = kept;
            Removed = removed;
            Problems = problems;
        }

        /// <summary>Levels read from their files, unreadable ones included.</summary>
        public int Parsed { get; }

        /// <summary>Levels already in the cache.</summary>
        public int Kept { get; }

        /// <summary>Levels dropped because they are no longer installed.</summary>
        public int Removed { get; }

        /// <summary>Files that could not be read, as "folder/file: reason". Their levels lack those difficulties.</summary>
        public IReadOnlyList<string> Problems { get; }
    }

    /// <summary>
    /// The token texts of every installed level, keyed by level hash, so that each level is parsed
    /// once. A level's hash changes with its files, so a cached entry never goes stale; levels that
    /// fail to read are cached too, without the failed difficulties.
    /// </summary>
    /// <remarks>
    /// File format, little-endian: u32 magic, u32 <see cref="FormatVersion"/>, i32 level count; per
    /// level its 20 hash bytes and u16 difficulty count; per difficulty u8 characteristic,
    /// u8 difficulty, i32 token count, the tokens, and an f32 time per token.
    /// </remarks>
    public sealed class TokenCache
    {
        /// <summary>
        /// Bump whenever <see cref="DifficultyReader"/> or <see cref="Tokenizer"/> would give other tokens
        /// for the same files: a cache of another version is discarded and the library parsed again.
        /// </summary>
        public const uint FormatVersion = 2;

        private const uint Magic = 0x31435450; // "PTC1"

        private readonly ConcurrentDictionary<string, CachedDifficulty[]> _levels;
        private volatile bool _unsaved;

        private TokenCache(ConcurrentDictionary<string, CachedDifficulty[]> levels) => _levels = levels;

        public int Count => _levels.Count;

        /// <summary>
        /// Whether levels were added or removed since the cache was loaded or saved, cancelled updates
        /// included: an update that finds nothing to do may still follow one that did.
        /// </summary>
        public bool HasUnsavedChanges => _unsaved;

        public static TokenCache Empty() => new(new ConcurrentDictionary<string, CachedDifficulty[]>(StringComparer.Ordinal));

        /// <summary>
        /// The cache saved at <paramref name="path"/>; empty when there is none, it is damaged, or it
        /// has another <see cref="FormatVersion"/>.
        /// </summary>
        public static TokenCache Load(string path)
        {
            if (!File.Exists(path))
            {
                return Empty();
            }
            try
            {
                using var reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16));
                if (reader.ReadUInt32() != Magic || reader.ReadUInt32() != FormatVersion)
                {
                    return Empty();
                }
                var cache = Empty();
                var levels = reader.ReadInt32();
                for (var i = 0; i < levels; i++)
                {
                    var hash = LevelHash.Format(ReadBytes(reader, LevelHash.Size));
                    var difficulties = new CachedDifficulty[reader.ReadUInt16()];
                    for (var d = 0; d < difficulties.Length; d++)
                    {
                        var characteristic = (Characteristic)reader.ReadByte();
                        var difficulty = (Difficulty)reader.ReadByte();
                        var tokens = ReadBytes(reader, reader.ReadInt32());
                        var times = new float[tokens.Length];
                        for (var t = 0; t < times.Length; t++)
                        {
                            times[t] = reader.ReadSingle();
                        }
                        difficulties[d] = new CachedDifficulty(characteristic, difficulty, tokens, times);
                    }
                    cache._levels[hash] = difficulties;
                }
                return cache;
            }
            catch (Exception e) when (e is IOException or ArgumentOutOfRangeException or OutOfMemoryException)
            {
                return Empty();
            }
        }

        /// <summary>Writes the cache next to <paramref name="path"/>, then replaces the file.</summary>
        public void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            var temporary = path + ".tmp";
            using (var writer = new BinaryWriter(new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)))
            {
                writer.Write(Magic);
                writer.Write(FormatVersion);
                var levels = _levels.ToArray();
                writer.Write(levels.Length);
                var hash = new byte[LevelHash.Size];
                foreach (var level in levels)
                {
                    LevelHash.Write(level.Key, hash);
                    writer.Write(hash);
                    writer.Write((ushort)level.Value.Length);
                    foreach (var difficulty in level.Value)
                    {
                        writer.Write((byte)difficulty.Characteristic);
                        writer.Write((byte)difficulty.Difficulty);
                        writer.Write(difficulty.Tokens.Length);
                        writer.Write(difficulty.Tokens);
                        foreach (var seconds in difficulty.Times)
                        {
                            writer.Write(seconds);
                        }
                    }
                }
            }
            File.Delete(path);
            File.Move(temporary, path);
            _unsaved = false;
        }

        /// <summary>
        /// Makes the cache hold exactly <paramref name="levels"/>: drops levels no longer listed and
        /// parses, in parallel, those not cached yet. Levels with the same hash are parsed once. When
        /// cancelled, the levels parsed so far stay.
        /// </summary>
        /// <param name="progress">The share of new levels parsed, 0 to 1; called from several threads.</param>
        public CacheUpdate Update(IEnumerable<InstalledLevel> levels, IProgress<double>? progress = null, CancellationToken cancellation = default)
        {
            var wanted = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var level in levels)
            {
                var hash = LevelHash.Normalize(level.Hash);
                if (!wanted.ContainsKey(hash))
                {
                    wanted.Add(hash, level.Folder);
                }
            }

            var removed = 0;
            foreach (var hash in _levels.Keys)
            {
                if (!wanted.ContainsKey(hash) && _levels.TryRemove(hash, out _))
                {
                    removed++;
                    _unsaved = true;
                }
            }

            var missing = wanted.Where(level => !_levels.ContainsKey(level.Key)).ToList();
            var problems = new ConcurrentBag<string>();
            var done = 0;
            Parallel.ForEach(missing, new ParallelOptions { CancellationToken = cancellation }, level =>
            {
                _levels[level.Key] = Parse(level.Value, problems);
                _unsaved = true;
                progress?.Report((double)Interlocked.Increment(ref done) / missing.Count);
            });
            return new CacheUpdate(missing.Count, wanted.Count - missing.Count, removed, problems.OrderBy(p => p, StringComparer.Ordinal).ToList());
        }

        /// <summary>
        /// 40 hex digits that change exactly when <see cref="WriteIndex"/> would write another index: with
        /// the set of levels that have a readable difficulty, or with either format version. A level's
        /// tokens follow from its hash, so the hashes stand in for the tokens.
        /// </summary>
        public string Fingerprint()
        {
            var levels = _levels.Where(l => l.Value.Length > 0).Select(l => l.Key).OrderBy(h => h, StringComparer.Ordinal).ToList();
            var bytes = new byte[8 + levels.Count * LevelHash.Size];
            BitConverter.GetBytes(FormatVersion).CopyTo(bytes, 0);
            BitConverter.GetBytes(IndexWriter.FormatVersion).CopyTo(bytes, 4);
            var hash = new byte[LevelHash.Size];
            for (var i = 0; i < levels.Count; i++)
            {
                LevelHash.Write(levels[i], hash);
                hash.CopyTo(bytes, 8 + i * LevelHash.Size);
            }
            using var sha1 = SHA1.Create();
            return LevelHash.Format(sha1.ComputeHash(bytes));
        }

        /// <summary>
        /// Writes the index files of every cached level to <paramref name="directory"/>, in hash order;
        /// <see cref="SuffixArrayBuilder.Build"/> then makes it searchable. Levels without a readable
        /// difficulty are left out.
        /// </summary>
        public void WriteIndex(string directory)
        {
            using var writer = new IndexWriter(directory);
            foreach (var level in _levels.Where(l => l.Value.Length > 0).OrderBy(l => l.Key, StringComparer.Ordinal))
            {
                writer.AddMap(level.Key);
                foreach (var difficulty in level.Value)
                {
                    writer.AddDifficulty(difficulty.Characteristic, difficulty.Difficulty, difficulty.Tokens, difficulty.Times);
                }
            }
        }

        private static CachedDifficulty[] Parse(string folder, ConcurrentBag<string> problems)
        {
            var name = Path.GetFileName(folder);
            MapInfo info;
            try
            {
                using var text = File.OpenText(FindFile(folder, "info.dat"));
                info = MapInfo.Read(text);
            }
            catch (Exception e) when (IsUnreadable(e))
            {
                problems.Add($"{name}/info.dat: {e.Message}");
                return [];
            }

            var difficulties = new List<CachedDifficulty>(info.Difficulties.Count);
            var tokens = new List<byte>();
            var times = new List<float>();
            BpmTimeline? audioTimeline = null;
            foreach (var difficulty in info.Difficulties)
            {
                try
                {
                    DifficultyFile file;
                    // Unbuffered: the reader has its own buffer.
                    using (var stream = new FileStream(FindFile(folder, difficulty.FileName), FileMode.Open, FileAccess.Read, FileShare.Read, 1))
                    {
                        file = DifficultyReader.Read(stream);
                    }
                    var timeline = BpmTimeline.ForDifficulty(file, info.Bpm, () => audioTimeline ??= AudioTimeline(folder, info, problems));
                    tokens.Clear();
                    times.Clear();
                    Tokenizer.Tokenize(file.Notes, timeline, tokens, times);
                    difficulties.Add(new CachedDifficulty(
                        BeatmapLabels.ParseCharacteristic(difficulty.Characteristic), BeatmapLabels.ParseDifficulty(difficulty.Difficulty), tokens.ToArray(), times.ToArray()));
                }
                catch (Exception e) when (IsUnreadable(e))
                {
                    problems.Add($"{name}/{difficulty.FileName}: {e.Message}");
                }
            }
            return difficulties.ToArray();
        }

        /// <summary>The tempo of a level's v4 difficulties; the info file's BPM if its audio data file can't be read.</summary>
        private static BpmTimeline AudioTimeline(string folder, MapInfo info, ConcurrentBag<string> problems)
        {
            if (info.AudioDataFileName is { } name)
            {
                try
                {
                    using var text = File.OpenText(FindFile(folder, name));
                    return BpmTimeline.FromAudioData(text, info.Bpm);
                }
                catch (Exception e) when (IsUnreadable(e))
                {
                    problems.Add($"{Path.GetFileName(folder)}/{name}: {e.Message}");
                }
            }
            return BpmTimeline.Constant(info.Bpm);
        }

        /// <summary>
        /// <paramref name="folder"/>/<paramref name="name"/>, matching the name without regard to case as
        /// Windows does, so the same maps read on Linux.
        /// </summary>
        private static string FindFile(string folder, string name)
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                return path;
            }
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                if (string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
            throw new FileNotFoundException("The file is missing.", path);
        }

        private static bool IsUnreadable(Exception e) =>
            e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException;

        private static byte[] ReadBytes(BinaryReader reader, int count)
        {
            var bytes = reader.ReadBytes(count);
            return bytes.Length == count ? bytes : throw new EndOfStreamException();
        }

        private readonly struct CachedDifficulty
        {
            public CachedDifficulty(Characteristic characteristic, Difficulty difficulty, byte[] tokens, float[] times)
            {
                Characteristic = characteristic;
                Difficulty = difficulty;
                Tokens = tokens;
                Times = times;
            }

            public Characteristic Characteristic { get; }

            public Difficulty Difficulty { get; }

            /// <summary>The difficulty's text, ending in <see cref="Tokenizer.End"/>.</summary>
            public byte[] Tokens { get; }

            /// <summary>Per token, seconds into the song at which its group starts.</summary>
            public float[] Times { get; }
        }
    }
}
