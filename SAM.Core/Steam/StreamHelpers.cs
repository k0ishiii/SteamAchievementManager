/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace SAM.Core.Steam
{
    /// <summary>
    /// Primitive readers for Valve's binary key-values format.
    /// </summary>
    /// <remarks>
    /// Everything these read comes out of a file this application does not write, so running
    /// out of input is always an error rather than something to paper over: every reader either
    /// returns exactly what it was asked for or throws <see cref="EndOfStreamException"/>, which
    /// the parser turns into a clean failure. The <c>Debug.Assert</c> checks these used to carry
    /// did the opposite on both counts -- a release build silently carried on with whatever was
    /// left in the buffer, and a debug build terminated the whole process on a truncated file.
    /// </remarks>
    internal static class StreamHelpers
    {
        /// <summary>
        /// Reads one byte. <see cref="Stream.ReadByte"/> reports the end of the stream as -1,
        /// which the plain cast this replaces turned into 0xFF -- a byte indistinguishable from
        /// real data.
        /// </summary>
        public static byte ReadValueU8(this Stream stream)
        {
            var value = stream.ReadByte();
            if (value < 0)
            {
                throw new EndOfStreamException();
            }
            return (byte)value;
        }

        public static int ReadValueS32(this Stream stream)
        {
            Span<byte> data = stackalloc byte[4];
            stream.ReadExactly(data);
            return BinaryPrimitives.ReadInt32LittleEndian(data);
        }

        public static uint ReadValueU32(this Stream stream)
        {
            Span<byte> data = stackalloc byte[4];
            stream.ReadExactly(data);
            return BinaryPrimitives.ReadUInt32LittleEndian(data);
        }

        public static ulong ReadValueU64(this Stream stream)
        {
            Span<byte> data = stackalloc byte[8];
            stream.ReadExactly(data);
            return BinaryPrimitives.ReadUInt64LittleEndian(data);
        }

        public static float ReadValueF32(this Stream stream)
        {
            Span<byte> data = stackalloc byte[4];
            stream.ReadExactly(data);
            return BinaryPrimitives.ReadSingleLittleEndian(data);
        }

        /// <summary>
        /// Reads a string up to, and consuming, a terminator in the given encoding.
        /// </summary>
        /// <remarks>
        /// The buffer grows geometrically, so a long string costs linear time. The fixed
        /// 128-byte growth step this replaces re-copied the whole buffer every 128 bytes, which
        /// made a single unterminated run through a maximum-size schema quadratic -- terabytes
        /// of copying, a hang rather than a parse failure. The terminator is also matched on
        /// its raw bytes instead of by decoding every character into a throwaway string first.
        /// </remarks>
        internal static string ReadStringInternalDynamic(this Stream stream, Encoding encoding, char end)
        {
            var terminator = encoding.GetBytes(new[] { end });
            var characterSize = terminator.Length;
            if (characterSize < 1 || characterSize > 4)
            {
                throw new ArgumentException("unsupported terminator encoding", nameof(encoding));
            }

            Span<byte> character = stackalloc byte[4];
            character = character.Slice(0, characterSize);

            var data = new byte[128 * characterSize];
            int length = 0;

            while (true)
            {
                stream.ReadExactly(character);

                if (character.SequenceEqual(terminator) == true)
                {
                    break;
                }

                if (length + characterSize > data.Length)
                {
                    Array.Resize(ref data, data.Length * 2);
                }

                character.CopyTo(data.AsSpan(length));
                length += characterSize;
            }

            return length == 0 ? "" : encoding.GetString(data, 0, length);
        }

        public static string ReadStringUnicode(this Stream stream)
        {
            return stream.ReadStringInternalDynamic(Encoding.UTF8, '\0');
        }
    }
}
