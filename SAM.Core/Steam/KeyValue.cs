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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.IO;

namespace SAM.Core.Steam
{
    public class KeyValue
    {
        private const long _MaximumSchemaLength = 64 * 1024 * 1024;

        // Real schemas nest a handful of levels deep (app id, "stats", each entry, "display",
        // language). This is far beyond any of that and exists only to turn a maliciously or
        // corruptly deep chain of None nodes into a clean parse failure instead of a
        // StackOverflowException, which .NET cannot catch and would take the whole process
        // down with it.
        private const int _MaximumNestingDepth = 128;

        private static readonly KeyValue _Invalid = new();
        public string Name = "<root>";
        public KeyValueType Type = KeyValueType.None;
        public object Value;
        public bool Valid;

        public List<KeyValue> Children = null;

        /// <summary>
        /// The first child named <paramref name="key"/>, compared case-insensitively, or an
        /// invalid node when there is none.
        /// </summary>
        /// <remarks>
        /// First match, not the only match: Valve's own reader resolves a repeated key to the
        /// first one and carries on, so a file Steam itself reads without complaint must not
        /// make this throw. The <c>SingleOrDefault</c> this replaces raised
        /// <see cref="InvalidOperationException"/> on any duplicate, failing a whole schema load
        /// over one repeated name -- and it scanned every sibling on every lookup even when the
        /// first one matched. The comparison is ordinal for the same reason: Valve compares key
        /// names byte-wise, and a culture-aware comparison is both slower and able to equate
        /// names Steam treats as distinct.
        /// </remarks>
        public KeyValue this[string key]
        {
            get
            {
                if (this.Children == null)
                {
                    return _Invalid;
                }

                foreach (var child in this.Children)
                {
                    if (string.Equals(child.Name, key, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        return child;
                    }
                }

                return _Invalid;
            }
        }

        public string AsString(string defaultValue)
        {
            if (this.Valid == false)
            {
                return defaultValue;
            }

            if (this.Value == null)
            {
                return defaultValue;
            }

            return this.Value.ToString();
        }

        public int AsInteger(int defaultValue)
        {
            if (this.Valid == false)
            {
                return defaultValue;
            }

            switch (this.Type)
            {
                case KeyValueType.String:
                case KeyValueType.WideString:
                {
                    return TryParseInteger((string)this.Value, out int value) == false
                        ? defaultValue
                        : value;
                }

                case KeyValueType.Int32:
                {
                    return (int)this.Value;
                }

                case KeyValueType.Float32:
                {
                    return (int)((float)this.Value);
                }

                case KeyValueType.UInt64:
                {
                    return (int)((ulong)this.Value & 0xFFFFFFFF);
                }
            }

            return defaultValue;
        }

        public float AsFloat(float defaultValue)
        {
            if (this.Valid == false)
            {
                return defaultValue;
            }

            switch (this.Type)
            {
                case KeyValueType.String:
                case KeyValueType.WideString:
                {
                    return float.TryParse((string)this.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) == false
                        ? defaultValue
                        : value;
                }

                case KeyValueType.Int32:
                {
                    return (int)this.Value;
                }

                case KeyValueType.Float32:
                {
                    return (float)this.Value;
                }

                case KeyValueType.UInt64:
                {
                    return (ulong)this.Value & 0xFFFFFFFF;
                }
            }

            return defaultValue;
        }

        public bool AsBoolean(bool defaultValue)
        {
            if (this.Valid == false)
            {
                return defaultValue;
            }

            switch (this.Type)
            {
                case KeyValueType.String:
                case KeyValueType.WideString:
                {
                    return TryParseInteger((string)this.Value, out int value) == false
                        ? defaultValue
                        : value != 0;
                }

                case KeyValueType.Int32:
                {
                    return ((int)this.Value) != 0;
                }

                case KeyValueType.Float32:
                {
                    return ((int)((float)this.Value)) != 0;
                }

                case KeyValueType.UInt64:
                {
                    return ((ulong)this.Value) != 0;
                }
            }

            return defaultValue;
        }

        /// <summary>
        /// Parses a number the way Valve wrote it, whatever this machine's regional settings are.
        /// </summary>
        /// <remarks>
        /// Steam writes numbers with a period for the decimal separator on every system. The
        /// culture-sensitive overloads these readers used before read that text through the
        /// user's own culture instead, and on a machine set to Italian, German, French and many
        /// others -- where the period is the thousands separator -- a float stat's "0.5" parsed
        /// as 5 and "100.5" as 1005, silently corrupting the limits every edit is validated
        /// against.
        /// </remarks>
        private static bool TryParseInteger(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        public override string ToString()
        {
            if (this.Valid == false)
            {
                return "<invalid>";
            }

            if (this.Type == KeyValueType.None)
            {
                return this.Name;
            }

            return $"{this.Name} = {this.Value}";
        }

        /// <summary>
        /// Reads and parses a binary key-values file without blocking the caller: the read
        /// is asynchronous and the parse runs on the thread pool. Schemas for large games
        /// run to several megabytes, which is long enough to stall the UI noticeably.
        /// </summary>
        public static async Task<KeyValue> LoadAsBinaryAsync(string path, CancellationToken cancellationToken)
        {
            var data = await AsyncFile
                .TryReadAllBytesAsync(path, _MaximumSchemaLength, cancellationToken)
                .ConfigureAwait(false);
            if (data == null)
            {
                return null;
            }

            return await Task.Run(() => ParseBinary(data), cancellationToken).ConfigureAwait(false);
        }

        private static KeyValue ParseBinary(byte[] data)
        {
            try
            {
                using (MemoryStream input = new(data, false))
                {
                    KeyValue kv = new();
                    if (kv.ReadAsBinary(input) == false)
                    {
                        return null;
                    }
                    return kv;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Only the outermost call can meaningfully ask whether the whole stream was
        /// consumed -- a nested node's own read always stops well short of the end of the
        /// buffer, at whatever byte its enclosing level continues from. That check belongs
        /// here, once, rather than at every recursion depth.
        /// </summary>
        public bool ReadAsBinary(Stream input)
        {
            return this.ReadAsBinary(input, 0) && input.Position == input.Length;
        }

        private bool ReadAsBinary(Stream input, int depth)
        {
            if (depth > _MaximumNestingDepth)
            {
                return false;
            }

            this.Children = new();
            try
            {
                while (true)
                {
                    var type = (KeyValueType)input.ReadValueU8();

                    if (type == KeyValueType.End)
                    {
                        break;
                    }

                    KeyValue current = new()
                    {
                        Type = type,
                        Name = input.ReadStringUnicode(),
                    };

                    switch (type)
                    {
                        case KeyValueType.None:
                        {
                            // The depth limit only bites here, but a failure at any depth has
                            // to unwind every level above it rather than being treated as an
                            // empty child -- otherwise parsing would carry on from a stream
                            // position the format never actually reached.
                            if (current.ReadAsBinary(input, depth + 1) == false)
                            {
                                return false;
                            }
                            break;
                        }

                        case KeyValueType.String:
                        {
                            current.Valid = true;
                            current.Value = input.ReadStringUnicode();
                            break;
                        }

                        case KeyValueType.WideString:
                        {
                            throw new FormatException("wstring is unsupported");
                        }

                        case KeyValueType.Int32:
                        {
                            current.Valid = true;
                            current.Value = input.ReadValueS32();
                            break;
                        }

                        case KeyValueType.UInt64:
                        {
                            current.Valid = true;
                            current.Value = input.ReadValueU64();
                            break;
                        }

                        case KeyValueType.Float32:
                        {
                            current.Valid = true;
                            current.Value = input.ReadValueF32();
                            break;
                        }

                        case KeyValueType.Color:
                        {
                            current.Valid = true;
                            current.Value = input.ReadValueU32();
                            break;
                        }

                        case KeyValueType.Pointer:
                        {
                            current.Valid = true;
                            current.Value = input.ReadValueU32();
                            break;
                        }

                        default:
                        {
                            throw new FormatException();
                        }
                    }

                    if (input.Position >= input.Length)
                    {
                        throw new FormatException();
                    }

                    this.Children.Add(current);
                }

                this.Valid = true;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
