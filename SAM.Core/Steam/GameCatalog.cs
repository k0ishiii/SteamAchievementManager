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
using System.Xml;
using SAM.Core.Caching;
using SAM.Core.Net;

namespace SAM.Core.Steam
{
    public readonly struct GameListEntry
    {
        public readonly uint Id;
        public readonly string Type;

        public GameListEntry(uint id, string type)
        {
            this.Id = id;
            this.Type = type;
        }
    }

    /// <summary>
    /// Fetches and parses the master game list. A recent local copy is used without touching
    /// the network; a stale copy is still preferable to no list at all when the download
    /// fails, so the app stays usable offline.
    /// </summary>
    public static class GameCatalog
    {
        private const string _CacheCategory = "lists";
        private const string _CacheIdentity = "https://gib.me/sam/games.xml";

        private static readonly Uri _ListUri = new(_CacheIdentity);
        private static readonly TimeSpan _FreshFor = TimeSpan.FromHours(12);

        public static async Task<List<GameListEntry>> LoadAsync(CancellationToken cancellationToken)
        {
            DiskAssetCache cache = new(_CacheCategory);
            var key = CacheKey.FromIdentity(_CacheIdentity);

            if (cache.TryGetAge(key, out var age) == true && age < _FreshFor)
            {
                var fresh = await cache.TryReadAsync(key, cancellationToken).ConfigureAwait(false);
                var cached = TryParse(fresh);
                if (cached != null)
                {
                    return cached;
                }
            }

            var downloadResult = await HttpDownloader.TryGetBytesAsync(_ListUri, cancellationToken).ConfigureAwait(false);
            var downloaded = downloadResult.Data;
            var parsed = TryParse(downloaded);
            if (parsed != null)
            {
                await cache.WriteAsync(key, downloaded, cancellationToken).ConfigureAwait(false);
                return parsed;
            }

            var stale = await cache.TryReadAsync(key, cancellationToken).ConfigureAwait(false);
            var fallback = TryParse(stale);
            if (fallback != null)
            {
                return fallback;
            }

            throw new InvalidOperationException("could not download the game list, and no cached copy is available");
        }

        /// <summary>
        /// Reads the list in one forward pass, by the rules of the XPath query it replaced: the
        /// <c>game</c> children of a <c>games</c> root, each element's text as its id, and the
        /// whole list refused when the document is damaged or an id is not a number. The picker
        /// reads the list, about 97,000 games, at every start; the document tree the query needed
        /// was most of that read's time and allocations, and was thrown away at once.
        /// Internal rather than private purely so it can be driven directly by tests without a network.
        /// </summary>
        internal static List<GameListEntry> TryParse(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return null;
            }

            try
            {
                // Comments, processing instructions and whitespace between elements are no part
                // of an element's text in XPath either.
                XmlReaderSettings settings = new()
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    CloseInput = false,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true,
                    IgnoreWhitespace = true,
                };

                // An entry takes at least sixteen bytes in the published list, so this is room
                // for all of them in one allocation instead of a series of ever larger copies.
                List<GameListEntry> entries = new(data.Length / 16);
                var text = new char[32];

                using (MemoryStream stream = new(data, false))
                using (var reader = XmlReader.Create(stream, settings))
                {
                    if (reader.MoveToContent() != XmlNodeType.Element || IsUnqualified(reader, "games") == false)
                    {
                        return null;
                    }

                    if (reader.IsEmptyElement == false)
                    {
                        reader.Read();
                        while (reader.Depth > 0)
                        {
                            if (reader.NodeType != XmlNodeType.Element)
                            {
                                reader.Read();
                                continue;
                            }

                            if (IsUnqualified(reader, "game") == false)
                            {
                                reader.Skip();
                                continue;
                            }

                            var type = reader.GetAttribute("type");

                            // Range-checked rather than cast: a cast wraps, which turned an id past
                            // uint.MaxValue into some other, real app, and a negative one into a huge
                            // one. Zero is not an app either.
                            var id = ReadId(reader, ref text);
                            if (id <= 0 || id > uint.MaxValue)
                            {
                                continue;
                            }

                            entries.Add(new((uint)id, string.IsNullOrEmpty(type) == true ? "normal" : type));
                        }
                    }

                    // Read on to the end: a document that is damaged after the list is refused just
                    // like one damaged inside it.
                    while (reader.Read() == true)
                    {
                    }
                }

                return entries.Count > 0 ? entries : null;
            }
            catch (XmlException)
            {
                return null;
            }
            catch (FormatException)
            {
                return null;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        private static bool IsUnqualified(XmlReader reader, string localName)
        {
            return reader.LocalName == localName && reader.NamespaceURI.Length == 0;
        }

        /// <summary>
        /// The id in the <c>game</c> element the reader is on, read as XPath reads an element's
        /// value (the text of every text and CDATA node inside it, nested elements included) and
        /// parsed as <see cref="XmlConvert.ToInt64(string)"/> parses it, into a buffer reused for
        /// every entry rather than a string each. Leaves the reader past the element.
        /// </summary>
        private static long ReadId(XmlReader reader, ref char[] text)
        {
            var length = 0;
            if (reader.IsEmptyElement == false)
            {
                var depth = reader.Depth;
                while (reader.Read() == true && reader.Depth > depth)
                {
                    if (reader.NodeType != XmlNodeType.Text &&
                        reader.NodeType != XmlNodeType.CDATA &&
                        reader.NodeType != XmlNodeType.SignificantWhitespace)
                    {
                        continue;
                    }

                    int read;
                    while ((read = reader.ReadValueChunk(text, length, text.Length - length)) > 0)
                    {
                        length += read;
                        if (length == text.Length)
                        {
                            Array.Resize(ref text, text.Length * 2);
                        }
                    }
                }
            }

            reader.Read();
            return long.Parse(text.AsSpan(0, length), NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
    }
}
