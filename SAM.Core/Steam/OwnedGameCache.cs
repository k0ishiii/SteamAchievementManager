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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Caching;

namespace SAM.Core.Steam
{
    /// <summary>
    /// Where the picker keeps the games an account owned when it last finished checking the whole
    /// game list, so that the next start can show them at once instead of after that check.
    /// </summary>
    public interface IOwnedGameStore
    {
        /// <summary>The games last found for <paramref name="steamId"/>, or an empty list.</summary>
        Task<List<GameListEntry>> LoadAsync(ulong steamId, CancellationToken cancellationToken);

        Task SaveAsync(ulong steamId, IReadOnlyCollection<GameListEntry> games, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Keeps each account's owned games in the disk cache, under a key derived from its SteamID64,
    /// so the file name says nothing about the account.
    /// </summary>
    /// <remarks>
    /// The list only decides what the picker checks first. Every game on it is asked about again
    /// (<see cref="ISteamLibraryService.OwnsApp"/>) before it is shown, so a stale or damaged list
    /// can make a start slower but never shows a game the account no longer owns. A file that is
    /// not exactly in the format below is ignored whole.
    /// </remarks>
    public sealed class OwnedGameCache : IOwnedGameStore
    {
        internal const string Header = "SAM owned games 1";

        /// <summary>Far beyond any library (the whole game list is under 100,000 entries).</summary>
        internal const int MaximumEntries = 200_000;

        private const int _MaximumTypeLength = 16;
        private const string _CacheCategory = "lists";

        public async Task<List<GameListEntry>> LoadAsync(ulong steamId, CancellationToken cancellationToken)
        {
            if (steamId == 0)
            {
                return new();
            }

            DiskAssetCache cache = new(_CacheCategory);
            var data = await cache.TryReadAsync(KeyFor(steamId), cancellationToken).ConfigureAwait(false);
            return TryParse(data) ?? new();
        }

        public async Task SaveAsync(ulong steamId, IReadOnlyCollection<GameListEntry> games, CancellationToken cancellationToken)
        {
            if (steamId == 0 || games == null)
            {
                return;
            }

            DiskAssetCache cache = new(_CacheCategory);
            await cache.WriteAsync(KeyFor(steamId), Serialize(games), cancellationToken).ConfigureAwait(false);
        }

        internal static string KeyFor(ulong steamId) =>
            CacheKey.FromIdentity("owned-games:" + steamId.ToString(CultureInfo.InvariantCulture));

        internal static byte[] Serialize(IEnumerable<GameListEntry> games)
        {
            StringBuilder builder = new();
            builder.Append(Header).Append('\n');
            foreach (var game in games)
            {
                if (game.Id == 0 || IsValidType(game.Type) == false)
                {
                    continue;
                }

                builder.Append(game.Id.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(game.Type).Append('\n');
            }

            return Encoding.UTF8.GetBytes(builder.ToString());
        }

        /// <summary>
        /// The entries in <paramref name="data"/>, or <see langword="null"/> unless every line is
        /// well formed: the header, then one <c>id type</c> line per game. Internal for the tests.
        /// </summary>
        internal static List<GameListEntry> TryParse(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return null;
            }

            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(data);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }

            var lines = text.Split('\n');
            if (lines[0] != Header)
            {
                return null;
            }

            List<GameListEntry> entries = new();
            HashSet<uint> seen = new();
            for (var i = 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Length == 0 && i == lines.Length - 1)
                {
                    break;
                }

                var space = line.IndexOf(' ');
                if (space <= 0 ||
                    uint.TryParse(line.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out var id) == false ||
                    id == 0)
                {
                    return null;
                }

                var type = line.Substring(space + 1);
                if (IsValidType(type) == false || entries.Count >= MaximumEntries)
                {
                    return null;
                }

                if (seen.Add(id) == true)
                {
                    entries.Add(new(id, type));
                }
            }

            return entries;
        }

        /// <summary>The game list's types are short lowercase words ("normal", "demo", "mod", "junk").</summary>
        private static bool IsValidType(string type)
        {
            if (string.IsNullOrEmpty(type) == true || type.Length > _MaximumTypeLength)
            {
                return false;
            }

            foreach (var c in type)
            {
                if ((c < 'a' || c > 'z') && (c < '0' || c > '9'))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
