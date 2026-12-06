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
using System.Text;
using SAM.Core.Steam;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.ViewModels
{
    /// <summary>What the account badge is showing, and why.</summary>
    public enum SteamAccountState
    {
        /// <summary>The account is known; Steam is still fetching its avatar.</summary>
        Loading,

        /// <summary>Steam's own persona name and avatar for the account the window opened with.</summary>
        Ready,

        /// <summary>Steam reports that the account has no avatar: the name shows with the plain glyph.</summary>
        NoAvatar,

        /// <summary>This Steam client offers no persona name or avatar reads: the account shows as its SteamID64.</summary>
        Unavailable,

        /// <summary>Steam's answer for the avatar could not be read: the name shows with the plain glyph.</summary>
        Failed,

        /// <summary>Steam reports that no account is signed in.</summary>
        SignedOut,

        /// <summary>Steam is signed in to another account than the one the window opened with. Final.</summary>
        AccountChanged,

        /// <summary>The Steam pipe has gone. Final.</summary>
        Disconnected,
    }

    /// <summary>
    /// The account badge's model: the account a window opened with, its persona name and avatar as Steam
    /// has them now, and the states in which neither can honestly be shown.
    /// </summary>
    /// <remarks>
    /// Everything comes from Steam's interfaces at run time. Nothing is read from disk or the network,
    /// nothing is written, and only one avatar is held: the opened account's, dropped the moment Steam
    /// reports no account, another account or no connection. Driven from the thread that owns the Steam
    /// pipe: the owning view model calls <see cref="Poll"/> on every callback pump.
    /// </remarks>
    public sealed class SteamAccountViewModel : ObservableObject, IDisposable
    {
        /// <summary>Pump ticks between two checks of the signed-in account: one second at 100 ms a tick.</summary>
        internal const int PollInterval = 10;

        /// <summary>The longest persona name shown. Steam's own limit is 32 characters.</summary>
        internal const int MaximumNameLength = 64;

        private readonly ISteamAccountSource _Source;
        private readonly ulong _OpenedSteamId;
        private SteamAccountState _State;
        private string _PersonaName;
        private AccountAvatar _Avatar;
        private int _TicksSinceCheck;
        private ulong? _UnconfirmedSteamId;
        private bool _IsDisposed;

        public SteamAccountViewModel(ISteamAccountSource source)
        {
            this._Source = source ?? throw new ArgumentNullException(nameof(source));
            this._OpenedSteamId = source.ActiveSteamId;
            this.SteamIdText = this._OpenedSteamId.ToString(CultureInfo.InvariantCulture);

            source.PersonaStateChanged += this.OnPersonaStateChanged;
            source.AvatarLoaded += this.OnAvatarLoaded;
            source.Disconnected += this.OnDisconnected;

            if (source.IsConnected == false)
            {
                this._State = SteamAccountState.Disconnected;
            }
            else if (this._OpenedSteamId == 0)
            {
                this._State = SteamAccountState.SignedOut;
            }
            else
            {
                this.LoadProfile();
            }
        }

        /// <summary>
        /// Raised once, when Steam turns out to be signed in to another account than the one the window
        /// opened with. The owning view model stops writing; the badge already shows no account.
        /// </summary>
        public event Action AccountChanged;

        public SteamAccountState State => this._State;

        /// <summary>The SteamID64 of the account the window opened with.</summary>
        public ulong SteamId => this._OpenedSteamId;

        public string SteamIdText { get; }

        /// <summary>Steam's persona name for the opened account, or <see langword="null"/> when not known.</summary>
        public string PersonaName => this._PersonaName;

        /// <summary>
        /// The opened account's avatar while Steam is signed in to it and has one; otherwise
        /// <see langword="null"/>, and the badge shows its plain glyph.
        /// </summary>
        public AccountAvatar Avatar => this._Avatar;

        /// <summary>The name the badge shows: the persona name, else the SteamID64, else why there is no account.</summary>
        public string DisplayName => this._State switch
        {
            SteamAccountState.SignedOut => "Not signed in",
            SteamAccountState.AccountChanged => "Account changed",
            SteamAccountState.Disconnected => "Steam not running",
            _ => this._PersonaName ?? this.SteamIdText,
        };

        /// <summary>Whether the badge stands for no usable account right now.</summary>
        public bool NeedsAttention => this._State
            is SteamAccountState.SignedOut
            or SteamAccountState.AccountChanged
            or SteamAccountState.Disconnected;

        /// <summary>One sentence for the tooltip and for screen readers.</summary>
        public string Description
        {
            get
            {
                var who = this._PersonaName == null
                    ? _($"SteamID64 {this.SteamIdText}")
                    : _($"{this._PersonaName} (SteamID64 {this.SteamIdText})");

                return this._State switch
                {
                    SteamAccountState.Loading => _($"Steam account {who}. Loading its avatar from Steam."),
                    SteamAccountState.Ready => _($"Steam account {who}."),
                    SteamAccountState.NoAvatar => _($"Steam account {who}. The account has no avatar."),
                    SteamAccountState.Unavailable => _($"Steam account {who}. This Steam client does not provide the persona name or avatar."),
                    SteamAccountState.Failed => _($"Steam account {who}. Steam's avatar image could not be read."),
                    SteamAccountState.SignedOut => "Steam reports that no account is signed in.",
                    SteamAccountState.AccountChanged => _($"Steam is now signed in to another account than the one this window opened with (SteamID64 {this.SteamIdText})."),
                    _ => "Steam is no longer running.",
                };
            }
        }

        private bool IsFinal => this._State is SteamAccountState.AccountChanged or SteamAccountState.Disconnected;

        /// <summary>
        /// Called on every callback pump. Every <see cref="PollInterval"/> calls it asks Steam which account
        /// is signed in.
        /// </summary>
        public void Poll()
        {
            if (this._IsDisposed == true || this.IsFinal == true)
            {
                return;
            }

            this._TicksSinceCheck++;
            if (this._TicksSinceCheck < PollInterval)
            {
                return;
            }

            this._TicksSinceCheck = 0;
            this.CheckSignedInAccount();
        }

        /// <summary>
        /// Compares the account Steam is signed in to with the one the window opened with. A different
        /// answer counts only when the next check repeats it, so one odd read cannot take a window offline,
        /// and a real switch is seen within two checks.
        /// </summary>
        private void CheckSignedInAccount()
        {
            ulong current;
            try
            {
                current = this._Source.CurrentSteamId;
            }
            catch (Exception)
            {
                // Unreadable is not an answer either way.
                return;
            }

            if (current == this._OpenedSteamId)
            {
                this._UnconfirmedSteamId = null;
                if (current != 0 && this._State == SteamAccountState.SignedOut)
                {
                    // Signed back in to the same account.
                    this.LoadProfile();
                }
                else if (this._State == SteamAccountState.Loading)
                {
                    // In case the AvatarImageLoaded callback came and went before anyone listened.
                    this.ReadAvatar();
                }

                return;
            }

            if (this._UnconfirmedSteamId != current)
            {
                this._UnconfirmedSteamId = current;
                return;
            }

            this._UnconfirmedSteamId = null;
            if (current == 0)
            {
                this._PersonaName = null;
                this.Show(SteamAccountState.SignedOut, null);
                return;
            }

            this._PersonaName = null;
            this.Show(SteamAccountState.AccountChanged, null);
            this.AccountChanged?.Invoke();
        }

        private void LoadProfile()
        {
            bool canRead;
            try
            {
                canRead = this._Source.CanReadProfile;
            }
            catch (Exception)
            {
                canRead = false;
            }

            if (canRead == false)
            {
                this._PersonaName = null;
                this.Show(SteamAccountState.Unavailable, null);
                return;
            }

            this.ReadPersonaName();
            this.ReadAvatar();
        }

        private void ReadPersonaName()
        {
            string name;
            try
            {
                name = this._Source.GetPersonaName();
            }
            catch (Exception)
            {
                name = null;
            }

            this._PersonaName = NormalizePersonaName(name);
        }

        private void ReadAvatar()
        {
            AvatarRead read;
            try
            {
                read = this._Source.ReadAvatar(this._OpenedSteamId);
            }
            catch (Exception)
            {
                read = AvatarRead.WithStatus(AvatarReadStatus.Invalid);
            }

            switch (read.Status)
            {
                case AvatarReadStatus.Ready when read.Avatar.SteamId == this._OpenedSteamId:
                    this.Show(SteamAccountState.Ready, read.Avatar);
                    break;

                case AvatarReadStatus.Loading:
                    this.Show(SteamAccountState.Loading, null);
                    break;

                case AvatarReadStatus.None:
                    this.Show(SteamAccountState.NoAvatar, null);
                    break;

                case AvatarReadStatus.Unavailable:
                    this._PersonaName = null;
                    this.Show(SteamAccountState.Unavailable, null);
                    break;

                default:
                    // Invalid, or an image that belongs to some other account.
                    this.Show(SteamAccountState.Failed, null);
                    break;
            }
        }

        private void Show(SteamAccountState state, AccountAvatar avatar)
        {
            this._State = state;
            this._Avatar = avatar;
            this.Raise(
                nameof(this.State),
                nameof(this.PersonaName),
                nameof(this.Avatar),
                nameof(this.DisplayName),
                nameof(this.NeedsAttention),
                nameof(this.Description));
        }

        private void OnPersonaStateChanged(ulong steamId, int flags)
        {
            if (this._IsDisposed == true ||
                steamId != this._OpenedSteamId ||
                this.IsFinal == true ||
                this._State == SteamAccountState.SignedOut ||
                this._State == SteamAccountState.Unavailable)
            {
                return;
            }

            if ((flags & PersonaChangeFlags.Name) != 0)
            {
                this.ReadPersonaName();
                this.Raise(nameof(this.PersonaName), nameof(this.DisplayName), nameof(this.Description));
            }

            if ((flags & PersonaChangeFlags.Avatar) != 0)
            {
                this.ReadAvatar();
            }
        }

        private void OnAvatarLoaded(ulong steamId)
        {
            if (this._IsDisposed == true || steamId != this._OpenedSteamId || this._State != SteamAccountState.Loading)
            {
                return;
            }

            this.ReadAvatar();
        }

        private void OnDisconnected()
        {
            if (this._IsDisposed == true || this._State == SteamAccountState.Disconnected)
            {
                return;
            }

            this._PersonaName = null;
            this.Show(SteamAccountState.Disconnected, null);
        }

        /// <summary>
        /// The persona name as the badge can show it: control characters removed, trimmed, at most
        /// <see cref="MaximumNameLength"/> characters including the ellipsis that marks a cut (never
        /// splitting a surrogate pair), and <see langword="null"/> when nothing is left.
        /// </summary>
        internal static string NormalizePersonaName(string value)
        {
            if (string.IsNullOrWhiteSpace(value) == true)
            {
                return null;
            }

            StringBuilder builder = new(value.Length);
            foreach (var c in value)
            {
                if (char.IsControl(c) == false)
                {
                    builder.Append(c);
                }
            }

            var name = builder.ToString().Trim();
            if (name.Length == 0)
            {
                return null;
            }

            if (name.Length > MaximumNameLength)
            {
                // One character is kept back for the ellipsis.
                var cut = MaximumNameLength - 1;
                if (char.IsHighSurrogate(name[cut - 1]) == true)
                {
                    cut--;
                }

                name = string.Concat(name.AsSpan(0, cut), "\u2026");
            }

            return name;
        }

        public void Dispose()
        {
            if (this._IsDisposed == true)
            {
                return;
            }

            this._IsDisposed = true;
            this._Source.PersonaStateChanged -= this.OnPersonaStateChanged;
            this._Source.AvatarLoaded -= this.OnAvatarLoaded;
            this._Source.Disconnected -= this.OnDisconnected;
        }
    }
}
