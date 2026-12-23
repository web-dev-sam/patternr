using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Patternr.Core.Maps
{
    /// <summary>
    /// A forward-only reader of UTF-8 JSON that allocates nothing per value: it reads the few fields a
    /// difficulty file needs and skips everything else byte by byte.
    /// </summary>
    /// <remarks>
    /// The game's Mono runs a Boehm collector over a large heap, and a general JSON reader boxes every
    /// number and allocates every property name: about 4 bytes of garbage per byte of JSON, 6.5 GB for
    /// the 801 local maps, which in the game took minutes of collections. Skipping is lenient: it only
    /// tracks strings and nesting, so malformed JSON inside skipped values goes unnoticed.
    /// </remarks>
    internal sealed class JsonScanner
    {
        private const int KeyCapacity = 32;
        private const int NumberCapacity = 64;

        // One read buffer per thread: parsing runs on many threads, each file after the other.
        [ThreadStatic]
        private static byte[]? t_buffer;

        private static readonly double[] PowersOf10 =
        [
            1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
            1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
        ];

        private readonly Stream _stream;
        private readonly byte[] _buffer;
        private readonly byte[] _key = new byte[KeyCapacity];
        private readonly byte[] _number = new byte[NumberCapacity];
        private int _position;
        private int _end;
        private long _offset;
        private int _keyLength;

        public JsonScanner(Stream stream)
        {
            _stream = stream;
            _buffer = t_buffer ??= new byte[1 << 16];
            if (Peek() == 0xEF)
            {
                // UTF-8 byte order mark.
                if (Next() != 0xEF || Next() != 0xBB || Next() != 0xBF)
                {
                    throw Error("Expected a UTF-8 byte order mark");
                }
            }
        }

        /// <summary>The name of the property <see cref="NextProperty"/> stopped at; -1 if longer than any we look for.</summary>
        public int KeyLength => _keyLength;

        public byte KeyByte(int index) => _key[index];

        public bool KeyIs(string name)
        {
            if (_keyLength != name.Length)
            {
                return false;
            }
            for (var i = 0; i < name.Length; i++)
            {
                if (_key[i] != name[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>The next byte that isn't whitespace, without consuming it; -1 at the end.</summary>
        public int PeekToken()
        {
            while (true)
            {
                var c = Peek();
                if (c is ' ' or '\t' or '\n' or '\r')
                {
                    _position++;
                }
                else
                {
                    return c;
                }
            }
        }

        public void Expect(char c)
        {
            if (PeekToken() != c)
            {
                throw Error($"Expected '{c}'");
            }
            _position++;
        }

        /// <summary>
        /// Inside an object, after its <c>{</c>: moves to the next property's value, its name in the key,
        /// or past the <c>}</c> and returns false. <paramref name="first"/> starts true.
        /// </summary>
        public bool NextProperty(ref bool first)
        {
            if (!NextItem(ref first, '}'))
            {
                return false;
            }
            if (PeekToken() != '"')
            {
                throw Error("Expected a property name");
            }
            _position++;
            ReadKey();
            Expect(':');
            return true;
        }

        /// <summary>Inside an array, after its <c>[</c>: moves to the next element, or past the <c>]</c> and returns false.</summary>
        public bool NextElement(ref bool first) => NextItem(ref first, ']');

        /// <summary>Consumes a <c>null</c> and returns true, or leaves any other value.</summary>
        public bool TryNull()
        {
            if (PeekToken() != 'n')
            {
                return false;
            }
            Literal("null");
            return true;
        }

        /// <summary>A number, or a string holding one; null is 0.</summary>
        public double ReadNumber()
        {
            var c = PeekToken();
            if (c == 'n')
            {
                Literal("null");
                return 0;
            }
            if (c == '"')
            {
                _position++;
                var text = ReadStringBody();
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : throw Error($"Expected a number, not \"{text}\"");
            }

            // Kept for the rare number that needs the full parser.
            var length = 0;
            var negative = false;
            ulong mantissa = 0;
            int digits = 0, exponent = 0;
            // False once digits beyond the 19 a ulong holds were dropped.
            var exact = true;
            if (c == '-')
            {
                negative = true;
                _number[length++] = (byte)Next();
            }
            var sawDigit = false;
            for (var fraction = false; ;)
            {
                c = Peek();
                if (c is >= '0' and <= '9')
                {
                    sawDigit = true;
                    if (mantissa != 0 || c != '0')
                    {
                        if (digits < 19)
                        {
                            mantissa = mantissa * 10 + (ulong)(c - '0');
                            digits++;
                            if (fraction)
                            {
                                exponent--;
                            }
                        }
                        else
                        {
                            exact = false;
                            if (!fraction)
                            {
                                exponent++;
                            }
                        }
                    }
                    else if (fraction)
                    {
                        exponent--;
                    }
                }
                else if (c == '.' && !fraction)
                {
                    fraction = true;
                }
                else
                {
                    break;
                }
                Keep(ref length);
            }
            if (!sawDigit)
            {
                throw Error("Expected a number");
            }
            if (c is 'e' or 'E')
            {
                Keep(ref length);
                var negativeExponent = false;
                c = Peek();
                if (c is '+' or '-')
                {
                    negativeExponent = c == '-';
                    Keep(ref length);
                }
                var value = 0;
                while ((c = Peek()) is >= '0' and <= '9')
                {
                    value = Math.Min(value * 10 + (c - '0'), 10000);
                    Keep(ref length);
                }
                exponent += negativeExponent ? -value : value;
            }

            // Exact when both the digits and the power of ten are exact doubles (Clinger's fast path).
            if (exact && digits <= 15 && exponent >= -22 && exponent <= 22)
            {
                double result = mantissa;
                result = exponent < 0 ? result / PowersOf10[-exponent] : result * PowersOf10[exponent];
                return negative ? -result : result;
            }
            if (length > NumberCapacity)
            {
                // Dozens of digits: close enough for a beat or a column.
                var approximate = mantissa * Math.Pow(10, exponent);
                return negative ? -approximate : approximate;
            }
            return double.Parse(Encoding.ASCII.GetString(_number, 0, length), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>A string, or null for <c>null</c> or a value of another type, which is skipped.</summary>
        public string? ReadString()
        {
            if (PeekToken() != '"')
            {
                SkipValue();
                return null;
            }
            _position++;
            return ReadStringBody();
        }

        /// <summary>True for <c>true</c>; any other value is skipped and false.</summary>
        public bool ReadBoolean()
        {
            if (PeekToken() == 't')
            {
                Literal("true");
                return true;
            }
            SkipValue();
            return false;
        }

        public void SkipValue()
        {
            var c = PeekToken();
            if (c == '"')
            {
                _position++;
                SkipStringBody();
            }
            else if (c is '{' or '[')
            {
                SkipContainer();
            }
            else
            {
                // A number or a literal: up to the next delimiter.
                var start = _offset + _position;
                while ((c = Peek()) != -1 && c is not (',' or '}' or ']' or ' ' or '\t' or '\n' or '\r'))
                {
                    _position++;
                }
                if (_offset + _position == start)
                {
                    throw Error("Expected a value");
                }
            }
        }

        public InvalidDataException Error(string what) => new($"{what} at byte {_offset + _position}.");

        private bool NextItem(ref bool first, char close)
        {
            var c = PeekToken();
            if (!first)
            {
                if (c == ',')
                {
                    _position++;
                    c = PeekToken();
                }
                else if (c != close)
                {
                    throw Error($"Expected ',' or '{close}'");
                }
            }
            first = false;
            if (c == close)
            {
                // Also after a trailing comma, which editors sometimes leave.
                _position++;
                return false;
            }
            if (c == -1)
            {
                throw Error("Unexpected end");
            }
            return true;
        }

        private int Peek() => _position < _end || Fill() ? _buffer[_position] : -1;

        private int Next() => _position < _end || Fill() ? _buffer[_position++] : -1;

        private bool Fill()
        {
            _offset += _end;
            _position = 0;
            _end = _stream.Read(_buffer, 0, _buffer.Length);
            return _end > 0;
        }

        /// <summary>Consumes the current byte into the number buffer, as far as it holds.</summary>
        private void Keep(ref int length)
        {
            var b = (byte)Next();
            if (length < NumberCapacity)
            {
                _number[length] = b;
            }
            length++;
        }

        private void Literal(string text)
        {
            foreach (var c in text)
            {
                if (Next() != c)
                {
                    throw Error($"Expected '{text}'");
                }
            }
        }

        private void ReadKey()
        {
            _keyLength = 0;
            while (true)
            {
                var b = Next();
                if (b == -1)
                {
                    throw Error("Unterminated string");
                }
                if (b == '"')
                {
                    return;
                }
                if (b == '\\')
                {
                    // An escaped name is none we look for.
                    Next();
                    _keyLength = -1;
                }
                else if (_keyLength == KeyCapacity)
                {
                    _keyLength = -1;
                }
                else if (_keyLength >= 0)
                {
                    _key[_keyLength++] = (byte)b;
                }
            }
        }

        /// <summary>After the opening quote; for the few strings we keep, such as the version.</summary>
        private string ReadStringBody()
        {
            var bytes = new System.Collections.Generic.List<byte>();
            while (true)
            {
                var b = Next();
                if (b == -1)
                {
                    throw Error("Unterminated string");
                }
                if (b == '"')
                {
                    return Encoding.UTF8.GetString(bytes.ToArray());
                }
                if (b == '\\')
                {
                    b = Next();
                }
                bytes.Add((byte)b);
            }
        }

        private void SkipStringBody()
        {
            while (true)
            {
                if (_position >= _end && !Fill())
                {
                    throw Error("Unterminated string");
                }
                var b = _buffer[_position++];
                if (b == '"')
                {
                    return;
                }
                if (b == '\\' && Next() == -1)
                {
                    throw Error("Unterminated string");
                }
            }
        }

        private void SkipContainer()
        {
            var depth = 0;
            while (true)
            {
                if (_position >= _end && !Fill())
                {
                    throw Error("Unexpected end");
                }
                var b = _buffer[_position++];
                if (b == '"')
                {
                    SkipStringBody();
                }
                else if (b is (byte)'{' or (byte)'[')
                {
                    depth++;
                }
                else if (b is (byte)'}' or (byte)']' && --depth == 0)
                {
                    return;
                }
            }
        }
    }
}
