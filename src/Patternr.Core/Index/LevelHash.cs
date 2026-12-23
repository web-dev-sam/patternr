using System;

namespace Patternr.Core.Index
{
    /// <summary>
    /// SongCore's level hash: the SHA-1 of a level's info and difficulty files as 40 hex digits, upper
    /// case (<c>custom_level_&lt;hash&gt;</c>). Stored as its 20 bytes.
    /// </summary>
    public static class LevelHash
    {
        public const int Size = 20;

        /// <summary>The hash in SongCore's form; lower case is accepted.</summary>
        /// <exception cref="ArgumentException">Not 40 hex digits.</exception>
        public static string Normalize(string hash)
        {
            if (hash.Length != Size * 2)
            {
                throw new ArgumentException($"A level hash has 40 hex digits: '{hash}'.", nameof(hash));
            }
            foreach (var c in hash)
            {
                if (Digit(c) < 0)
                {
                    throw new ArgumentException($"A level hash has 40 hex digits: '{hash}'.", nameof(hash));
                }
            }
            return hash.ToUpperInvariant();
        }

        internal static void Write(string hash, byte[] bytes)
        {
            for (var i = 0; i < Size; i++)
            {
                bytes[i] = (byte)((Digit(hash[2 * i]) << 4) | Digit(hash[2 * i + 1]));
            }
        }

        internal static unsafe string Format(byte[] bytes)
        {
            fixed (byte* pointer = bytes)
            {
                return Format(pointer);
            }
        }

        internal static unsafe string Format(byte* bytes)
        {
            var chars = new char[Size * 2];
            for (var i = 0; i < Size; i++)
            {
                chars[2 * i] = "0123456789ABCDEF"[bytes[i] >> 4];
                chars[2 * i + 1] = "0123456789ABCDEF"[bytes[i] & 0xF];
            }
            return new string(chars);
        }

        private static int Digit(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'A' and <= 'F' => c - 'A' + 10,
            >= 'a' and <= 'f' => c - 'a' + 10,
            _ => -1,
        };
    }
}
