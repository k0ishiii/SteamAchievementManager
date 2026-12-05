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
    /// Everything the achievement manager needs from the running Steam client.
    /// </summary>
    /// <remarks>
    /// As with <see cref="ISteamLibraryService"/>, every member belongs to the thread that
    /// opened the Steam pipe.
    /// </remarks>
    public interface ISteamStatsService : IDisposable
    {
        uint AppId { get; }

        /// <summary>
        /// Whether Steam was still answering as of the last callback pump. Once this goes
        /// false it stays false: the pipe cannot be re-established without restarting.
        /// </summary>
        bool IsConnected { get; }

        /// <summary>Raised once when the Steam pipe stops answering.</summary>
        event Action Disconnected;

        string AppName { get; }

        string CurrentLanguage { get; }

        /// <summary>Where Steam is installed; the stats schema lives under it.</summary>
        string InstallPath { get; }

        /// <summary>
        /// Asks Steam for the signed-in user's stats. <see cref="UserStatsReceived"/> follows.
        /// </summary>
        bool RequestUserStats();

        /// <summary>Raised with the Steam result code; 1 means success.</summary>
        event Action<int> UserStatsReceived;

        /// <summary>
        /// Raised with Steam's authoritative result for a <see cref="StoreStats"/> request.
        /// 1 is success. 8 (invalid parameter) means one or more of the values sent broke a
        /// schema constraint or was out of date, in which case Steam has already reverted them
        /// server-side and sent fresh values down, so the right response is to re-read rather
        /// than to treat the write as done. Steam reports one result for the whole store, not
        /// one per value.
        /// </summary>
        event Action<int> UserStatsStored;

        void RunCallbacks();

        bool TryGetAchievement(string id, out bool isAchieved, out DateTime? unlockTime);

        bool SetAchievement(string id, bool isAchieved);

        bool TryGetIntegerStat(string id, out int value);

        bool TryGetFloatStat(string id, out float value);

        bool SetIntegerStat(string id, int value);

        bool SetFloatStat(string id, float value);

        /// <summary>
        /// Asks Steam to commit everything set since the last store.
        /// </summary>
        /// <remarks>
        /// The boolean says only that the request was accepted locally -- that this app has
        /// published stats and the call was dispatched. Whether Steam actually persisted the
        /// values arrives later, and separately, on <see cref="UserStatsStored"/>. Treating a
        /// true return as confirmation is what let this application report a store that Steam
        /// had in fact rejected and rolled back.
        /// </remarks>
        bool StoreStats();

        bool ResetAllStats(bool includeAchievements);

        /// <summary>
        /// Asks Steam to populate its local cache of global unlock percentages for this app.
        /// Fire-and-forget: the result is read back later, per achievement, with
        /// <see cref="TryGetGlobalAchievementPercentage"/>.
        /// </summary>
        void RequestGlobalAchievementPercentages();

        /// <summary>
        /// Reads the globally-cached unlock percentage for one achievement, as a percentage
        /// in [0, 100]. False until a prior <see cref="RequestGlobalAchievementPercentages"/>
        /// has completed for this app, or for an unrecognised achievement id.
        /// </summary>
        bool TryGetGlobalAchievementPercentage(string id, out double percentage);

        /// <summary>
        /// The SteamID64 of the account Steam was signed in to when this service was created.
        /// </summary>
        ulong ActiveSteamId { get; }

        /// <summary>
        /// The SteamID64 Steam is signed in to right now, asked afresh, or 0 when it cannot be
        /// read. Compared with <see cref="ActiveSteamId"/> before a write, so a write never goes to
        /// a different account from the one on screen.
        /// </summary>
        ulong CurrentSteamId { get; }

        /// <summary>
        /// The currently signed-in account's persona name, or <see langword="null"/> when it
        /// could not be determined. See <see cref="LocalSteamProfile"/> for how this is
        /// obtained and why.
        /// </summary>
        string ActivePersonaName { get; }

        /// <summary>
        /// Path to the currently signed-in account's locally-cached avatar image, or
        /// <see langword="null"/> when none was found.
        /// </summary>
        string ActiveAvatarFilePath { get; }

        /// <summary>
        /// CDN address to download the avatar from when nothing local resolved, or
        /// <see langword="null"/> when no avatar hash is known at all.
        /// </summary>
        Uri ActiveAvatarFallbackUri { get; }
    }
}
