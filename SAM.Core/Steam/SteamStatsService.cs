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
using SAM.API;
using APICallbacks = SAM.API.Callbacks;
using APITypes = SAM.API.Types;

namespace SAM.Core.Steam
{
    /// <summary>
    /// <see cref="ISteamStatsService"/> backed by a live Steam client pipe.
    /// </summary>
    public sealed class SteamStatsService : ISteamStatsService
    {
        private readonly Client _Client;
        private readonly uint _AppId;
        private readonly APICallbacks.UserStatsReceived _UserStatsReceivedCallback;
        private readonly APICallbacks.UserStatsStored _UserStatsStoredCallback;

        /// <summary>
        /// Set once <see cref="Dispose"/> has run. Every outbound member reads this before it
        /// reaches the pipe, so disposal is a real boundary rather than only an unsubscribe.
        /// </summary>
        /// <remarks>
        /// Volatile for visibility, not for atomicity. This service belongs to the thread that
        /// opened the pipe, and in both shells that is also the thread that disposes it, so a
        /// check and the call after it cannot interleave with <see cref="Dispose"/> there; an
        /// operation resuming on a pool thread is the case that makes publishing the write
        /// worth doing. What this deliberately does not do is hold a lock across the native
        /// call: a caller already past its check finishes, exactly as a queued write already in
        /// progress does, and serialising every stat read behind a lock would cost the load
        /// path far more than that window is worth.
        /// </remarks>
        private volatile bool _IsDisposed;

        public SteamStatsService(Client client, uint appId)
        {
            this._Client = client ?? throw new ArgumentNullException(nameof(client));
            this._AppId = appId;

            this._UserStatsReceivedCallback = client.CreateAndRegisterCallback<APICallbacks.UserStatsReceived>();
            this._UserStatsReceivedCallback.OnRun += this.OnUserStatsReceived;

            this._UserStatsStoredCallback = client.CreateAndRegisterCallback<APICallbacks.UserStatsStored>();
            this._UserStatsStoredCallback.OnRun += this.OnUserStatsStored;

            this._Client.Disconnected += this.OnDisconnected;

            // SteamUser is only null against a Client that never completed Initialize, which
            // production never constructs a service from -- but several tests deliberately
            // exercise this class against exactly that, so the guard is real, not decorative.
            var installPath = API.Steam.GetInstallPath();
            this.InstallPath = installPath;
            this.ActiveSteamId = this._Client.SteamUser?.GetSteamId() ?? 0;
            this.ActivePersonaName = LocalSteamProfile.GetPersonaName(installPath, this.ActiveSteamId);
            this.ActiveAvatarFilePath = LocalSteamProfile.GetAvatarFilePath(installPath, this.ActiveSteamId);
            this.ActiveAvatarFallbackUri = LocalSteamProfile.GetAvatarCdnUri(installPath, this.ActiveSteamId);
        }

        public event Action<int> UserStatsReceived;

        public event Action<int> UserStatsStored;

        public event Action Disconnected;

        public bool IsConnected => this._IsDisposed == false && this._Client.IsConnected;

        public ulong ActiveSteamId { get; }

        public ulong CurrentSteamId => this._IsDisposed == true
            ? 0
            : this._Client.SteamUser?.GetSteamId() ?? 0;

        public string ActivePersonaName { get; }

        public string ActiveAvatarFilePath { get; }

        public Uri ActiveAvatarFallbackUri { get; }

        public uint AppId => this._AppId;

        public string AppName => this._IsDisposed == true
            ? null
            : this._Client.SteamApps001.GetAppData(this._AppId, "name");

        public string CurrentLanguage => this._IsDisposed == true
            ? null
            : this._Client.SteamApps008.GetCurrentGameLanguage();

        /// <summary>
        /// Resolved once, in the constructor. Steam's install path is a registry value that does
        /// not change while the client this service is attached to is running, and the property
        /// was re-reading the registry on every access -- including once per schema load.
        /// A read that fails or finds nothing still yields null here, exactly as before.
        /// </summary>
        public string InstallPath { get; }

        public bool RequestUserStats()
        {
            if (this._IsDisposed == true)
            {
                return false;
            }

            // Guarded the same way the constructor guards it, rather than contradicting it: a
            // Client that never completed Initialize has no SteamUser, and a request that cannot
            // even be addressed to an account is a request this method could not form -- which is
            // what its false return already means -- not an exception for the shell to surface.
            var steamUser = this._Client.SteamUser;
            if (steamUser == null)
            {
                return false;
            }

            var steamId = steamUser.GetSteamId();

            // This still triggers the UserStatsReceived callback, in addition to the
            // callresult. No need to implement callresults for the time being.
            return this._Client.SteamUserStats.RequestUserStats(steamId) != CallHandle.Invalid;
        }

        public void RunCallbacks()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._Client.RunCallbacks(false);
        }

        public bool TryGetAchievement(string id, out bool isAchieved, out DateTime? unlockTime)
        {
            isAchieved = false;
            unlockTime = null;

            if (this._IsDisposed == true)
            {
                return false;
            }

            if (this._Client.SteamUserStats.GetAchievementAndUnlockTime(id, out isAchieved, out var raw) == false)
            {
                unlockTime = null;
                return false;
            }

            unlockTime = isAchieved == true && raw > 0
                ? DateTimeOffset.FromUnixTimeSeconds(raw).LocalDateTime
                : null;
            return true;
        }

        public bool SetAchievement(string id, bool isAchieved)
            => this._IsDisposed == false && this._Client.SteamUserStats.SetAchievement(id, isAchieved);

        public bool TryGetIntegerStat(string id, out int value)
        {
            value = 0;
            return this._IsDisposed == false && this._Client.SteamUserStats.GetStatValue(id, out value);
        }

        public bool TryGetFloatStat(string id, out float value)
        {
            value = 0f;
            return this._IsDisposed == false && this._Client.SteamUserStats.GetStatValue(id, out value);
        }

        public bool SetIntegerStat(string id, int value)
            => this._IsDisposed == false && this._Client.SteamUserStats.SetStatValue(id, value);

        public bool SetFloatStat(string id, float value)
            => this._IsDisposed == false && this._Client.SteamUserStats.SetStatValue(id, value);

        public bool StoreStats()
            => this._IsDisposed == false && this._Client.SteamUserStats.StoreStats();

        public bool ResetAllStats(bool includeAchievements)
            => this._IsDisposed == false && this._Client.SteamUserStats.ResetAllStats(includeAchievements);

        public void RequestGlobalAchievementPercentages()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._Client.SteamUserStats.RequestGlobalAchievementPercentages();
        }

        public bool TryGetGlobalAchievementPercentage(string id, out double percentage)
        {
            percentage = 0d;

            if (this._IsDisposed == true)
            {
                return false;
            }

            if (this._Client.SteamUserStats.GetAchievementAchievedPercent(id, out var percent) == false)
            {
                return false;
            }

            percentage = percent;
            return true;
        }

        private void OnUserStatsReceived(APITypes.UserStatsReceived param)
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            // This callback arrives on the shared global-user pipe for whichever app just
            // asked Steam for its stats, not only for this one. A game running alongside SAM
            // requesting its own stats would otherwise be indistinguishable from SAM's own
            // request and trigger a reload here too.
            if (param.GameId != this._AppId)
            {
                return;
            }

            this.UserStatsReceived?.Invoke(param.Result);
        }

        private void OnUserStatsStored(APITypes.UserStatsStored param)
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            // Filtered on the same reasoning as OnUserStatsReceived: this arrives on the
            // shared global-user pipe, so a game running alongside SAM storing its own stats
            // would otherwise look like a verdict on this app's store.
            if (param.GameId != this._AppId)
            {
                return;
            }

            this.UserStatsStored?.Invoke(param.Result);
        }

        private void OnDisconnected()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this.Disconnected?.Invoke();
        }

        /// <summary>
        /// Unhooks from the Steam pipe. After this the callback is no longer registered, so a
        /// closed window can never be reached by an incoming IPC event, and every outbound
        /// member refuses to reach the pipe rather than calling into interfaces the owning
        /// <see cref="Client"/> is about to release -- see <see cref="_IsDisposed"/>.
        /// </summary>
        public void Dispose()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._IsDisposed = true;

            this._UserStatsReceivedCallback.OnRun -= this.OnUserStatsReceived;
            this._UserStatsStoredCallback.OnRun -= this.OnUserStatsStored;
            this._Client.Disconnected -= this.OnDisconnected;
            this._Client.UnregisterCallback(this._UserStatsReceivedCallback);
            this._Client.UnregisterCallback(this._UserStatsStoredCallback);
        }
    }
}
