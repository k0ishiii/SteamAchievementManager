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
using static SAM.Core.InvariantShorthand;
using APICallbacks = SAM.API.Callbacks;
using APITypes = SAM.API.Types;

namespace SAM.Core.Steam
{
    /// <summary>
    /// <see cref="ISteamLibraryService"/> backed by a live Steam client pipe.
    /// </summary>
    public sealed class SteamLibraryService : ISteamLibraryService
    {
        private const string _StoreAssetHost = "https://shared.cloudflare.steamstatic.com";
        private const string _CommunityAssetHost = "https://cdn.steamstatic.com";

        private readonly Client _Client;
        private readonly APICallbacks.AppDataChanged _AppDataChangedCallback;

        /// <summary>
        /// Set once <see cref="Dispose"/> has run. Every outbound member reads this before it
        /// reaches the pipe, exactly as <see cref="SteamStatsService"/> already does.
        /// </summary>
        /// <remarks>
        /// This used to guard only the callbacks coming back, not the calls going out, so a
        /// library refresh still unwinding after its window closed could reach through this
        /// service into interfaces the owning <see cref="Client"/> was about to release. Volatile
        /// for the same reason as the stats service's flag: visibility to a continuation, not
        /// atomicity with a call already past its check.
        /// </remarks>
        private volatile bool _IsDisposed;

        public SteamLibraryService(Client client)
        {
            this._Client = client ?? throw new ArgumentNullException(nameof(client));

            this._AppDataChangedCallback = client.CreateAndRegisterCallback<APICallbacks.AppDataChanged>();
            this._AppDataChangedCallback.OnRun += this.OnAppDataChanged;

            this._Client.Disconnected += this.OnDisconnected;

            // SteamUser is only null against a Client that never completed Initialize, which
            // production never constructs a service from -- guarded anyway, on the same
            // reasoning as the equivalent guard in SteamStatsService.
            var installPath = API.Steam.GetInstallPath();
            this.ActiveSteamId = this._Client.SteamUser?.GetSteamId() ?? 0;
            this.ActivePersonaName = LocalSteamProfile.GetPersonaName(installPath, this.ActiveSteamId);
            this.ActiveAvatarFilePath = LocalSteamProfile.GetAvatarFilePath(installPath, this.ActiveSteamId);
            this.ActiveAvatarFallbackUri = LocalSteamProfile.GetAvatarCdnUri(installPath, this.ActiveSteamId);
        }

        public event Action<uint> AppDataChanged;

        public event Action Disconnected;

        public bool IsConnected => this._IsDisposed == false && this._Client.IsConnected;

        public ulong ActiveSteamId { get; }

        public string ActivePersonaName { get; }

        public string ActiveAvatarFilePath { get; }

        public Uri ActiveAvatarFallbackUri { get; }

        public string CurrentLanguage => this._IsDisposed == true
            ? null
            : this._Client.SteamApps008.GetCurrentGameLanguage();

        public bool OwnsApp(uint appId)
            => this._IsDisposed == false && this._Client.SteamApps008.IsSubscribedApp(appId);

        public string GetAppName(uint appId) => this._IsDisposed == true
            ? null
            : this._Client.SteamApps001.GetAppData(appId, "name");

        public string GetCapsuleUrl(uint appId)
        {
            if (this._IsDisposed == true)
            {
                return null;
            }

            var language = this.CurrentLanguage;

            var candidate = this._Client.SteamApps001.GetAppData(appId, _($"small_capsule/{language}"));
            if (string.IsNullOrEmpty(candidate) == false)
            {
                return _($"{_StoreAssetHost}/store_item_assets/steam/apps/{appId}/{candidate}");
            }

            if (language != "english")
            {
                candidate = this._Client.SteamApps001.GetAppData(appId, "small_capsule/english");
                if (string.IsNullOrEmpty(candidate) == false)
                {
                    return _($"{_StoreAssetHost}/store_item_assets/steam/apps/{appId}/{candidate}");
                }
            }

            candidate = this._Client.SteamApps001.GetAppData(appId, "logo");
            if (string.IsNullOrEmpty(candidate) == false)
            {
                return _($"{_CommunityAssetHost}/steamcommunity/public/images/apps/{appId}/{candidate}.jpg");
            }

            return null;
        }

        public void RunCallbacks()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._Client.RunCallbacks(false);
        }

        private void OnAppDataChanged(APITypes.AppDataChanged param)
        {
            // Not filtered on anything but disposal. Re-reading a name and a capsule address
            // from Steam's own cache costs next to nothing, and a refresh that turns out not to
            // be needed changes nothing on screen.
            if (this._IsDisposed == true)
            {
                return;
            }

            this.AppDataChanged?.Invoke(param.Id);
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
        /// closed window can never be reached by an incoming IPC event.
        /// </summary>
        public void Dispose()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._IsDisposed = true;

            this._AppDataChangedCallback.OnRun -= this.OnAppDataChanged;
            this._Client.Disconnected -= this.OnDisconnected;
            this._Client.UnregisterCallback(this._AppDataChangedCallback);
        }
    }
}
