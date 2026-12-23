using System;
using System.IO;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.Core.Index
{
    /// <summary>
    /// The files of a pattern index in one directory. All are little-endian.
    /// <list type="bullet">
    /// <item><c>tokens.bin</c>: every difficulty's token text back to back, each ending in <see cref="Tokenizer.End"/>.</item>
    /// <item><c>diffs.bin</c>: per difficulty, 12 bytes: u32 start in <c>tokens.bin</c>, u32 map index,
    /// u8 <see cref="Characteristic"/>, u8 <see cref="Difficulty"/>, 2 bytes 0.</item>
    /// <item><c>times.bin</c>: per token of <c>tokens.bin</c>, an f32: seconds into the song at which its
    /// group starts.</item>
    /// <item><c>maps.bin</c>: per map, its <see cref="LevelHash"/> as 20 bytes.</item>
    /// <item><c>sa.bin</c>: u32 magic, u32 sort depth, then the suffix array: the start of every suffix
    /// that begins with a note, sorted by its first <i>depth</i> tokens (<see cref="SuffixArrayBuilder"/>).</item>
    /// </list>
    /// </summary>
    internal static class IndexFiles
    {
        public const string Tokens = "tokens.bin";
        public const string Times = "times.bin";
        public const string Difficulties = "diffs.bin";
        public const string Maps = "maps.bin";
        public const string SuffixArray = "sa.bin";

        /// <summary><see cref="SuffixArray"/> while it is built; a build resumes from it.</summary>
        public const string SuffixArrayPartial = "sa.bin.partial";

        public const uint SuffixArrayMagic = 0x31415350; // "PSA1"
        public const int SuffixArrayHeader = 8;
        public const int DifficultySize = 12;
    }

    /// <summary>
    /// Writes <c>tokens.bin</c>, <c>diffs.bin</c> and <c>maps.bin</c> map by map. Then
    /// <see cref="SuffixArrayBuilder.Build"/> makes the directory searchable.
    /// </summary>
    public sealed class IndexWriter : IDisposable
    {
        /// <summary>Bump whenever the index files change layout; part of <see cref="Library.TokenCache.Fingerprint"/>.</summary>
        public const uint FormatVersion = 2;

        private readonly BinaryWriter _tokens;
        private readonly BinaryWriter _times;
        private readonly BinaryWriter _difficulties;
        private readonly BinaryWriter _maps;
        private readonly byte[] _hash = new byte[LevelHash.Size];
        private int _mapCount;

        /// <summary>Starts a new index in <paramref name="directory"/>, replacing any index there.</summary>
        public IndexWriter(string directory)
        {
            Directory.CreateDirectory(directory);
            File.Delete(Path.Combine(directory, IndexFiles.SuffixArray));
            File.Delete(Path.Combine(directory, IndexFiles.SuffixArrayPartial));
            _tokens = Create(directory, IndexFiles.Tokens);
            _times = Create(directory, IndexFiles.Times);
            _difficulties = Create(directory, IndexFiles.Difficulties);
            _maps = Create(directory, IndexFiles.Maps);
        }

        /// <param name="levelHash">SongCore's hash of the level.</param>
        public void AddMap(string levelHash)
        {
            LevelHash.Write(LevelHash.Normalize(levelHash), _hash);
            _maps.Write(_hash);
            _mapCount++;
        }

        /// <summary>Adds a difficulty of the map added last.</summary>
        /// <param name="text">Its tokens from <see cref="Tokenizer.Tokenize"/>, ending in <see cref="Tokenizer.End"/>.</param>
        /// <param name="times">Seconds per token, as <see cref="Tokenizer.Tokenize"/> gives them.</param>
        public void AddDifficulty(Characteristic characteristic, Difficulty difficulty, byte[] text, float[] times)
        {
            if (times.Length != text.Length)
            {
                throw new ArgumentException("One time per token.", nameof(times));
            }
            if (_mapCount == 0)
            {
                throw new InvalidOperationException("Add a map before its difficulties.");
            }
            if (text.Length == 0 || text[text.Length - 1] != Tokenizer.End)
            {
                throw new ArgumentException("A difficulty's text ends in END.", nameof(text));
            }
            var start = _tokens.BaseStream.Position;
            if (start + text.Length > uint.MaxValue)
            {
                throw new InvalidOperationException("tokens.bin would outgrow 32-bit positions.");
            }

            _difficulties.Write((uint)start);
            _difficulties.Write((uint)(_mapCount - 1));
            _difficulties.Write((byte)characteristic);
            _difficulties.Write((byte)difficulty);
            _difficulties.Write((ushort)0);
            _tokens.Write(text);
            foreach (var seconds in times)
            {
                _times.Write(seconds);
            }
        }

        public void Dispose()
        {
            _tokens.Dispose();
            _times.Dispose();
            _difficulties.Dispose();
            _maps.Dispose();
        }

        private static BinaryWriter Create(string directory, string name) =>
            new(new FileStream(Path.Combine(directory, name), FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16));
    }
}
