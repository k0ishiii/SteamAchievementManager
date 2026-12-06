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
    /// The <see cref="ISteamAccountSource"/> half of both Steam services, written once: the signed-in
    /// account's id, persona name and avatar, and the two <c>ISteamFriends</c> callbacks that say when
    /// either changed. Every call is a read.
    /// </summary>
    /// <remarks>
    /// Tolerates a <see cref="Client"/> that never completed <c>Initialize</c> (tests construct the services
    /// against one) and a Steam client without <c>SteamFriends017</c>: each missing interface only makes
    /// its read come back empty.
    /// </remarks>
    internal sealed class SteamAccountReads : IDisposable
    {
        private readonly Client _Client;
        private readonly APICallbacks.PersonaStateChange _PersonaStateChangeCallback;
        private readonly APICallbacks.AvatarImageLoaded _AvatarImageLoadedCallback;
        private volatile bool _IsDisposed;

        public SteamAccountReads(Client client)
        {
            this._Client = client ?? throw new ArgumentNullException(nameof(client));
            this.ActiveSteamId = client.SteamUser?.GetSteamId() ?? 0;

            this._PersonaStateChangeCallback = client.CreateAndRegisterCallback<APICallbacks.PersonaStateChange>();
            this._PersonaStateChangeCallback.OnRun += this.OnPersonaStateChange;

            this._AvatarImageLoadedCallback = client.CreateAndRegisterCallback<APICallbacks.AvatarImageLoaded>();
            this._AvatarImageLoadedCallback.OnRun += this.OnAvatarImageLoaded;
        }

        public event Action<ulong, int> PersonaStateChanged;

        public event Action<ulong> AvatarLoaded;

        public ulong ActiveSteamId { get; }

        public ulong CurrentSteamId => this._IsDisposed == true
            ? 0
            : this._Client.SteamUser?.GetSteamId() ?? 0;

        public bool CanReadProfile => this._Client.SteamFriends != null && this._Client.SteamUtils != null;

        public string GetPersonaName()
        {
            var friends = this._Client.SteamFriends;
            return this._IsDisposed == true || friends == null ? null : friends.GetPersonaName();
        }

        public AvatarRead ReadAvatar(ulong steamId)
        {
            var friends = this._Client.SteamFriends;
            var utils = this._Client.SteamUtils;
            if (this._IsDisposed == true || friends == null || utils == null)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Unavailable);
            }

            return SteamAvatarReader.Read(steamId, friends.GetMediumFriendAvatar, utils.GetImageSize, utils.GetImageRGBA);
        }

        private void OnPersonaStateChange(APITypes.PersonaStateChange param)
        {
            if (this._IsDisposed == false)
            {
                this.PersonaStateChanged?.Invoke(param.SteamId, param.ChangeFlags);
            }
        }

        private void OnAvatarImageLoaded(APITypes.AvatarImageLoaded param)
        {
            if (this._IsDisposed == false)
            {
                this.AvatarLoaded?.Invoke(param.SteamId);
            }
        }

        public void Dispose()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._IsDisposed = true;

            this._PersonaStateChangeCallback.OnRun -= this.OnPersonaStateChange;
            this._AvatarImageLoadedCallback.OnRun -= this.OnAvatarImageLoaded;
            this._Client.UnregisterCallback(this._PersonaStateChangeCallback);
            this._Client.UnregisterCallback(this._AvatarImageLoadedCallback);
        }
    }
}
