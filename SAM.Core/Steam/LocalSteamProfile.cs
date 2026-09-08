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
using System.Globalization;
using System.IO;

namespace SAM.Core.Steam
{
    /// <summary>
    /// Reads the locally-cached persona name for a SteamID64 out of Steam's own
    /// <c>config/loginusers.vdf</c>.
    /// </summary>
    /// <remarks>
    /// A live persona name is a property of <c>ISteamFriends::GetPersonaName</c>, an
    /// interface this project has never bound. Binding it would mean guessing both a
    /// Steamworks interface version string and the full, precisely-ordered vtable layout
    /// behind it -- a much larger and less verifiable guess than wrapping an already-declared
    /// slot on an interface already bound elsewhere in this project (compare
    /// <c>SteamUserStats013.RequestGlobalAchievementPercentages</c>), and one where a wrong
    /// guess is invoked as a raw function pointer against a live Steam client rather than
    /// simply failing a unit test. Reading Steam's own login-users file instead -- the same
    /// file every established third-party Steam tool already relies on for this -- gets the
    /// name with no interop risk at all, at the cost of being only as fresh as Steam's last
    /// write to it.
    /// </remarks>
    public static class LocalSteamProfile
    {
        private const string _AvatarCdnHost = "https://avatars.steamstatic.com";

        /// <summary>The longest value this will treat as an avatar hash.</summary>
        private const int _MaximumAvatarHashLength = 64;

        /// <summary>
        /// Whether a value read out of <c>loginusers.vdf</c> is shaped like an avatar hash, and
        /// so is safe to compose into a file name or a URL.
        /// </summary>
        /// <remarks>
        /// Nothing here writes that file, so its contents are external input. Left unchecked, a
        /// value of <c>..\..\..\something</c> walks out of the avatars directory, and one of
        /// <c>C:\anything</c> does worse than that: <see cref="Path.Combine"/> discards its left
        /// operand entirely when the right one is rooted, so a rooted "hash" replaces the
        /// directory rather than extending it. The resolved path is then read and decoded, which
        /// is enough to turn an edited config file into an arbitrary-file-read attempt.
        ///
        /// The value is rejected rather than repaired. Rewriting an arbitrary string into some
        /// different, valid file name would only invent an entry nobody asked for, and would
        /// hide the fact that the file said something impossible.
        ///
        /// The rule is deliberately the narrowest one that is certainly true of a hash and
        /// certainly false of a path -- ASCII letters and digits, nothing else -- rather than an
        /// exact format. Steam's hashes are hex, but that shape cannot be pinned authoritatively
        /// from here: the current client does not write this key at all, and the only samples
        /// available are this project's own fixtures. A whitelist admits no separator, no drive
        /// letter and no dot, so it closes the traversal completely without asserting a format
        /// that may differ between Steam versions.
        /// </remarks>
        private static bool IsWellFormedAvatarHash(string value)
        {
            if (string.IsNullOrEmpty(value) == true || value.Length > _MaximumAvatarHashLength)
            {
                return false;
            }

            foreach (var c in value)
            {
                var isAsciiLetterOrDigit =
                    (c >= '0' && c <= '9') ||
                    (c >= 'a' && c <= 'z') ||
                    (c >= 'A' && c <= 'Z');
                if (isAsciiLetterOrDigit == false)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Looks up the persona name Steam last recorded for <paramref name="steamId64"/>.
        /// Best-effort: returns <see langword="null"/> for anything from a missing install
        /// path to a SteamID64 the file has no entry for, never throws.
        /// </summary>
        public static string GetPersonaName(string installPath, ulong steamId64)
        {
            if (string.IsNullOrEmpty(installPath) == true || steamId64 == 0)
            {
                return null;
            }

            try
            {
                var path = Path.Combine(installPath, "config", "loginusers.vdf");
                var kv = KeyValue.LoadAsText(path);
                if (kv == null)
                {
                    return null;
                }

                var idText = steamId64.ToString(CultureInfo.InvariantCulture);
                var name = kv["users"][idText]["PersonaName"].AsString(null);
                return string.IsNullOrEmpty(name) == true ? null : name;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Resolves the locally-cached avatar image for <paramref name="steamId64"/>: the
        /// hash Steam recorded for it in <c>loginusers.vdf</c>, then whichever of the file
        /// names Steam's own avatar cache has used over the years actually exists on disk,
        /// and failing that, a per-account file under <c>userdata</c> that a Steam install may
        /// have instead. Best-effort, exactly like <see cref="GetPersonaName"/>: returns
        /// <see langword="null"/> rather than throwing, and rather than pointing at a file
        /// that turns out not to be there.
        /// </summary>
        /// <remarks>
        /// Every candidate below is tried purely as "does this file exist" -- a candidate this
        /// install's Steam version never wrote is simply skipped, at the cost of nothing but
        /// one more <see cref="File.Exists"/> check, so the list can be generous without risk.
        /// One thing this deliberately does not do: guess a registry location for the avatar
        /// hash itself. <see cref="SAM.API.Steam.GetInstallPath"/> reads a real, documented registry
        /// value, but nothing about an avatar hash is known to live in the registry at all --
        /// inventing a key on the chance one might exist would only add a lookup that can never
        /// succeed. When neither local tier resolves, <see cref="GetAvatarCdnUri"/> is the
        /// remaining option: a network fetch of the same image from Steam's own CDN.
        /// </remarks>
        public static string GetAvatarFilePath(string installPath, ulong steamId64)
        {
            if (string.IsNullOrEmpty(installPath) == true || steamId64 == 0)
            {
                return null;
            }

            try
            {
                // The hash-named cache under config/avatars is tried first, since it is keyed
                // to the exact avatar Steam last recorded rather than just the account.
                if (TryGetAvatarHash(installPath, steamId64, out var hash) == true)
                {
                    var avatarsDirectory = Path.Combine(installPath, "config", "avatars");
                    foreach (var fileName in new[] { hash + "_full.jpg", hash + "_medium.jpg", hash + ".jpg", hash + ".png" })
                    {
                        var candidate = Path.Combine(avatarsDirectory, fileName);
                        if (File.Exists(candidate) == true)
                        {
                            return candidate;
                        }
                    }
                }

                // The account's 32-bit id -- the low 32 bits of its SteamID64 -- names its
                // folder under userdata, independently of whatever avatar hash (or lack of
                // one) loginusers.vdf recorded.
                var accountId32 = (uint)(steamId64 & 0xFFFFFFFFUL);
                var userDataCandidate = Path.Combine(
                    installPath, "userdata", accountId32.ToString(CultureInfo.InvariantCulture), "config", "avatar.jpg");
                if (File.Exists(userDataCandidate) == true)
                {
                    return userDataCandidate;
                }

                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Constructs the official Steam CDN URL for the avatar hash recorded for
        /// <paramref name="steamId64"/>, for the caller to fall back to only once
        /// <see cref="GetAvatarFilePath"/> has already come back with nothing local to show.
        /// This never touches the network itself -- it only builds the address -- and never
        /// throws: a missing install path, an unrecorded hash, or anything in between all
        /// simply mean there is nothing left to try, and the caller keeps its own placeholder.
        /// </summary>
        public static Uri GetAvatarCdnUri(string installPath, ulong steamId64)
        {
            if (TryGetAvatarHash(installPath, steamId64, out var hash) == false)
            {
                return null;
            }

            try
            {
                var url = _AvatarCdnHost + "/" + hash + "_full.jpg";
                return Uri.TryCreate(url, UriKind.Absolute, out var uri) == true ? uri : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Shared by both avatar lookups: the one place that reads the hash out of loginusers.vdf.</summary>
        private static bool TryGetAvatarHash(string installPath, ulong steamId64, out string hash)
        {
            hash = null;

            if (string.IsNullOrEmpty(installPath) == true || steamId64 == 0)
            {
                return false;
            }

            try
            {
                var path = Path.Combine(installPath, "config", "loginusers.vdf");
                var kv = KeyValue.LoadAsText(path);
                if (kv == null)
                {
                    return false;
                }

                var idText = steamId64.ToString(CultureInfo.InvariantCulture);
                var value = kv["users"][idText]["avatar"].AsString(null);
                if (IsWellFormedAvatarHash(value) == false)
                {
                    return false;
                }

                hash = value;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
