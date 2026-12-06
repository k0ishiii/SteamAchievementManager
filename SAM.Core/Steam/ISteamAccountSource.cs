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

namespace SAM.Core.Steam
{
    /// <summary>
    /// What the account badge needs from Steam: which account the session opened with, which one Steam
    /// is signed in to now, that account's persona name and avatar, and the callbacks that say either
    /// changed. Both shells' Steam services provide it.
    /// </summary>
    /// <remarks>
    /// Every member belongs to the thread that opened the Steam pipe, as with the services themselves.
    /// Everything here is a read; nothing writes to the account.
    /// </remarks>
    public interface ISteamAccountSource
    {
        /// <summary>The SteamID64 of the account Steam was signed in to when the session opened.</summary>
        ulong ActiveSteamId { get; }

        /// <summary>
        /// The SteamID64 Steam is signed in to right now, asked afresh, or 0 when Steam reports no account.
        /// The achievement manager compares it with <see cref="ActiveSteamId"/> before every write, so a
        /// write never goes to another account than the one on screen.
        /// </summary>
        ulong CurrentSteamId { get; }

        /// <summary>
        /// Whether Steam was still answering as of the last callback pump. Once this goes false it stays
        /// false: the pipe cannot be re-established without restarting.
        /// </summary>
        bool IsConnected { get; }

        /// <summary>Raised once when the Steam pipe stops answering.</summary>
        event Action Disconnected;

        /// <summary>
        /// Whether this Steam client provides the persona name and avatar reads (<c>SteamFriends017</c>).
        /// </summary>
        bool CanReadProfile { get; }

        /// <summary>
        /// The persona name of the account Steam is signed in to now, as Steam has it, or
        /// <see langword="null"/> when it cannot be read.
        /// </summary>
        string GetPersonaName();

        /// <summary>Reads an account's 64 x 64 avatar. See <see cref="SteamAvatarReader.Read"/>.</summary>
        AvatarRead ReadAvatar(ulong steamId);

        /// <summary>
        /// Raised with the SteamID64 and the <c>EPersonaChange</c> flags of an account whose persona
        /// changed (Steam's <c>PersonaStateChange_t</c>). Friends' changes arrive here too.
        /// </summary>
        event Action<ulong, int> PersonaStateChanged;

        /// <summary>
        /// Raised with the SteamID64 whose avatar Steam has just finished fetching
        /// (<c>AvatarImageLoaded_t</c>).
        /// </summary>
        event Action<ulong> AvatarLoaded;
    }
}
