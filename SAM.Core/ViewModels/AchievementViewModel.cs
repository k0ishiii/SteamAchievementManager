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
using System.Threading;
using SAM.Core.Caching;
using SAM.Core.Steam.Schema;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.ViewModels
{
    /// <summary>Where an achievement's change stands on its way to Steam.</summary>
    public enum AchievementChangeState
    {
        /// <summary>Nothing to store: what is shown is what Steam last confirmed.</summary>
        None,

        /// <summary>Changed here and not yet sent: nothing has changed in Steam.</summary>
        NotStored,

        /// <summary>Sent to Steam, which has not yet said whether it kept the change.</summary>
        Storing,

        /// <summary>Steam refused the store that carried this change, so it is still not stored.</summary>
        StoreFailed,

        /// <summary>
        /// Sent, but Steam never answered, so whether it was kept is unknown until Steam is read again.
        /// </summary>
        Unconfirmed,
    }

    /// <summary>
    /// One achievement, with the pending state the user is building up before a store.
    /// </summary>
    public sealed class AchievementViewModel : ObservableObject
    {
        private const string _IconHost = "https://cdn.steamstatic.com";

        /// <summary>Below this, a rarity badge is called out as ultra-rare.</summary>
        internal const double _UltraRareThreshold = 5.0;

        private readonly uint _AppId;
        private readonly SynchronizationContext _Context;
        private string _IconNormal;
        private string _IconLocked;

        private bool _IsAchieved;
        private bool _IsUnlocked;
        private bool _SentState;

        /// <summary>True from the moment a store carrying this achievement is sent until Steam's verdict on it.</summary>
        private bool _IsStoring;

        /// <summary>How the last store of this change ended when it did not end in a confirmation.</summary>
        private AchievementChangeState _LastOutcome;
        private DateTime? _UnlockTime;
        private bool _ShowSecretDetails;
        private double? _RarityPercentage;

        public AchievementViewModel(uint appId, AchievementDefinition definition, bool isAchieved, DateTime? unlockTime)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            this._AppId = appId;
            this._Context = SynchronizationContext.Current;
            this.Id = definition.Id;
            this.ApplyDefinition(definition);

            this._IsAchieved = isAchieved;
            this._IsUnlocked = isAchieved;
            this._UnlockTime = unlockTime;
        }

        public string Id { get; }

        public string Name { get; private set; }

        public string Description { get; private set; }

        public bool IsHidden { get; private set; }

        public int Permission { get; private set; }

        /// <summary>
        /// True while this achievement's real name, description and icon should be shown
        /// even though it is still hidden and locked -- set from a hover or the manager's
        /// "reveal hidden achievements" toggle. Has no effect once the achievement either
        /// isn't hidden or has actually been earned; both already show their real details.
        /// </summary>
        public bool ShowSecretDetails
        {
            get => this._ShowSecretDetails;
            set
            {
                if (this.Set(ref this._ShowSecretDetails, value) == false)
                {
                    return;
                }

                this.Raise(nameof(this.DisplayName), nameof(this.DisplayDescription), nameof(this.IconIdentity), nameof(this.IconUri));
            }
        }

        /// <summary>
        /// What is actually shown for the name: the real one, unless this is still a locked,
        /// unrevealed secret, in which case a generic placeholder stands in for it so the
        /// list doesn't spoil what earning it involves.
        /// </summary>
        public string DisplayName => this.IsObscured == false ? this.Name : "Hidden Achievement";

        /// <summary>See <see cref="DisplayName"/>; the same obscuring rule for the description.</summary>
        public string DisplayDescription => this.IsObscured == false
            ? this.Description
            : "This achievement is hidden until unlocked.";

        /// <summary>
        /// The globally-cached fraction of owners who have unlocked this achievement, as a
        /// percentage in [0, 100]. Null until Steam has actually supplied one.
        /// </summary>
        public double? RarityPercentage
        {
            get => this._RarityPercentage;
            internal set
            {
                if (this.Set(ref this._RarityPercentage, value) == true)
                {
                    this.Raise(nameof(this.IsUltraRare), nameof(this.RarityText));
                }
            }
        }

        /// <summary>True once a known rarity is under the ultra-rare threshold.</summary>
        public bool IsUltraRare => this._RarityPercentage.HasValue == true && this._RarityPercentage.Value < _UltraRareThreshold;

        /// <summary>A short "Rare: 1.4%" label for the badge, or null when rarity isn't known yet.</summary>
        /// <summary>
        /// The share of all the game's players who have unlocked it, from Steam's global statistics:
        /// "35.4% of players". It says nothing about this account, which the tick box shows.
        /// </summary>
        public string RarityText => this._RarityPercentage.HasValue == false
            ? null
            : this.IsUltraRare == true
                ? _($"Rare: {this._RarityPercentage.Value:0.0}% of players")
                : _($"{this._RarityPercentage.Value:0.0}% of players");

        /// <summary>
        /// Steam marks some achievements as owner-only. They are shown, but refuse to change.
        /// </summary>
        /// <remarks>
        /// An achievement's Permission packs two separate restriction flags into its low bits,
        /// and either one is Steam's way of saying this is not for a third-party tool to edit,
        /// so the mask is 3 (0b11) to catch both. Compare
        /// <see cref="StatViewModel.IsProtected"/>, which masks a stat's Permission with only
        /// bit 1: a stat's bit 0 is unrelated schema bookkeeping, not a protection flag, and
        /// folding it into the same mask there would lock stats Steam never actually restricts.
        /// </remarks>
        public bool IsProtected => (this.Permission & 3) != 0;

        /// <summary>Raised when a change to a protected achievement was refused.</summary>
        public event Action<AchievementViewModel> ProtectedChangeRejected;

        /// <summary>What Steam last told us. Only a successful store moves this.</summary>
        public bool IsAchieved
        {
            get => this._IsAchieved;
            private set => this.Set(ref this._IsAchieved, value);
        }

        /// <summary>What the user has asked for, which may differ until they store.</summary>
        public bool IsUnlocked
        {
            get => this._IsUnlocked;
            set
            {
                if (this._IsUnlocked == value)
                {
                    return;
                }

                if (this.IsProtected == true)
                {
                    this.ProtectedChangeRejected?.Invoke(this);
                    this.BounceBinding();
                    return;
                }

                this._IsUnlocked = value;
                this.ForgetLastOutcome();
                this.Raise(nameof(this.IsUnlocked), nameof(this.IsModified));
                this.RaiseChangeState();
                this.Changed?.Invoke(this);
            }
        }

        public bool IsModified => this._IsUnlocked != this._IsAchieved;

        /// <summary>
        /// Where this achievement's change stands: not stored, on its way to Steam, refused, or sent
        /// without an answer. Only a confirmation from Steam takes it back to <see cref="AchievementChangeState.None"/>.
        /// </summary>
        public AchievementChangeState ChangeState
        {
            get
            {
                if (this._IsStoring == true)
                {
                    return AchievementChangeState.Storing;
                }

                if (this.IsModified == false)
                {
                    return AchievementChangeState.None;
                }

                return this._LastOutcome == AchievementChangeState.None
                    ? AchievementChangeState.NotStored
                    : this._LastOutcome;
            }
        }

        /// <summary>The card's badge for <see cref="ChangeState"/>, or <see langword="null"/> for none.</summary>
        public string ChangeStateText => this.ChangeState switch
        {
            AchievementChangeState.NotStored => "NOT STORED",
            AchievementChangeState.Storing => "STORING\u2026",
            AchievementChangeState.StoreFailed => "STORE FAILED",
            AchievementChangeState.Unconfirmed => "UNCONFIRMED",
            _ => null,
        };

        /// <summary>What the badge means, in a sentence, for its tooltip and for screen readers.</summary>
        public string ChangeStateDescription => this.ChangeState switch
        {
            AchievementChangeState.NotStored => this._IsUnlocked == true
                ? "Will be unlocked in Steam when you press Store changes. Until then nothing has changed in Steam."
                : "Will be locked in Steam when you press Store changes. Until then nothing has changed in Steam.",
            AchievementChangeState.Storing => "Sent to Steam. Waiting for Steam to confirm that it kept the change.",
            AchievementChangeState.StoreFailed =>
                "Steam refused the last store, so this change is still not stored. Store changes tries again; Reload shows what Steam holds.",
            AchievementChangeState.Unconfirmed =>
                "Sent to Steam, but Steam never confirmed it, so it may or may not have been stored. Reload shows what Steam holds.",
            _ => null,
        };

        public DateTime? UnlockTime
        {
            get => this._UnlockTime;
            private set
            {
                if (this.Set(ref this._UnlockTime, value) == true)
                {
                    this.Raise(nameof(this.UnlockTimeText));
                }
            }
        }

        public string UnlockTimeText => this._UnlockTime.HasValue == true
            ? this._UnlockTime.Value.ToString("g")
            : "";

        /// <summary>Cache identity of the icon for the state currently being shown.</summary>
        public string IconIdentity
        {
            get
            {
                var icon = this.CurrentIconName;
                return icon == null ? null : CacheKey.ForAchievementIcon(this._AppId, icon);
            }
        }

        public Uri IconUri
        {
            get
            {
                var icon = this.CurrentIconName;
                if (icon == null)
                {
                    return null;
                }

                var url = _($"{_IconHost}/steamcommunity/public/images/apps/{this._AppId}/{icon}");
                return Uri.TryCreate(url, UriKind.Absolute, out var uri) == true ? uri : null;
            }
        }

        internal event Action<AchievementViewModel> Changed;

        /// <summary>
        /// Sets the pending state without consulting the protection rule, for bulk operations
        /// that must skip protected achievements rather than prompt for each one.
        /// </summary>
        internal bool TrySetUnlocked(bool value)
        {
            if (this.IsProtected == true || this._IsUnlocked == value)
            {
                return false;
            }

            this._IsUnlocked = value;
            this.ForgetLastOutcome();
            this.Raise(nameof(this.IsUnlocked), nameof(this.IsModified));
            this.RaiseChangeState();
            return true;
        }

        /// <summary>
        /// Writes the pending state through a service, and remembers it as the state a later
        /// confirmation of this store confirms. Returns false on refusal.
        /// </summary>
        internal bool Store(Steam.ISteamStatsService steam)
        {
            this._SentState = this._IsUnlocked;
            return steam.SetAchievement(this.Id, this._SentState);
        }

        /// <summary>A store carrying this achievement has been sent; its verdict is awaited.</summary>
        internal void MarkStoring()
        {
            this._IsStoring = true;
            this._LastOutcome = AchievementChangeState.None;
            this.RaiseChangeState();
        }

        /// <summary>The store that was to carry this achievement never went out.</summary>
        internal void MarkNotSent()
        {
            this._IsStoring = false;
            this.RaiseChangeState();
        }

        /// <summary>Steam refused the store that carried this achievement.</summary>
        internal void MarkStoreFailed()
        {
            this._IsStoring = false;
            this._LastOutcome = AchievementChangeState.StoreFailed;
            this.RaiseChangeState();
        }

        /// <summary>The store that carried this achievement was given up on before Steam answered.</summary>
        internal void MarkUnconfirmed()
        {
            this._IsStoring = false;
            this._LastOutcome = AchievementChangeState.Unconfirmed;
            this.RaiseChangeState();
        }

        /// <summary>
        /// Writes the last stored state back through a service, undoing a <see cref="Store"/>
        /// whose batch then failed before it could be committed. Returns false on refusal.
        /// </summary>
        internal bool RestoreStored(Steam.ISteamStatsService steam)
        {
            return steam.SetAchievement(this.Id, this._IsAchieved);
        }

        /// <summary>
        /// Accepts the state the last <see cref="Store"/> sent as the stored truth, once Steam
        /// has confirmed it.
        /// </summary>
        /// <remarks>
        /// The state that was sent, not whatever is pending by the time the confirmation lands.
        /// The screen stays usable while a store waits for Steam's verdict, and a box ticked or
        /// unticked in that window was never part of what Steam is confirming. Accepting the
        /// pending state reported that newer choice as stored -- and, with nothing then left
        /// pending, no later store ever sent it.
        /// </remarks>
        internal void AcceptStored(DateTime? storedAt)
        {
            this._IsStoring = false;
            this._LastOutcome = AchievementChangeState.None;
            this.IsAchieved = this._SentState;
            this.UnlockTime = this._SentState == true ? storedAt : null;
            this.Raise(
                nameof(this.IsModified),
                nameof(this.DisplayName),
                nameof(this.DisplayDescription),
                nameof(this.IconIdentity),
                nameof(this.IconUri));
            this.RaiseChangeState();
        }

        /// <summary>
        /// Refreshes this instance from a freshly read definition and value, so it can be
        /// reused across a reload instead of a new instance being constructed for the same
        /// achievement id.
        /// </summary>
        /// <remarks>
        /// Definition-derived display fields always move to the fresh values -- a redelivered
        /// schema can legitimately carry different text (a language change) or a different
        /// permission, and a reused instance must not go on showing what it was first
        /// constructed with. The pending choice is handled differently: an edit still pending
        /// is left untouched unless the achievement has become protected since it was staged,
        /// in which case it is dropped, exactly as attempting that same edit fresh right now
        /// would be refused by <see cref="TrySetUnlocked"/>. An achievement with nothing
        /// pending simply moves to mirror the fresh value, exactly as a newly constructed
        /// instance would have started out.
        /// </remarks>
        internal void RefreshStoredState(AchievementDefinition definition, bool isAchieved, DateTime? unlockTime)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            var hadPendingEdit = this.IsModified;

            this.ApplyDefinition(definition);
            this.IsAchieved = isAchieved;
            this.UnlockTime = unlockTime;

            if (hadPendingEdit == false || this.IsProtected == true)
            {
                this._IsUnlocked = isAchieved;
            }

            // A fresh read settles what an unanswered store left unknown: the box now either matches
            // Steam or is simply not stored. A refusal stays shown until the user acts on it.
            if (this._LastOutcome == AchievementChangeState.Unconfirmed)
            {
                this._LastOutcome = AchievementChangeState.None;
            }

            this.Raise(
                nameof(this.Name),
                nameof(this.Description),
                nameof(this.DisplayName),
                nameof(this.DisplayDescription),
                nameof(this.IsHidden),
                nameof(this.Permission),
                nameof(this.IsProtected),
                nameof(this.IsUnlocked),
                nameof(this.IsModified),
                nameof(this.IconIdentity),
                nameof(this.IconUri));
            this.RaiseChangeState();
        }

        /// <summary>
        /// Sets the fields derived from the schema definition. Shared by the constructor and by
        /// a reload's in-place refresh of a reused instance, so a redelivered schema with
        /// different display text, a different permission, or different icon names is not left
        /// stale on an instance that was reused rather than reconstructed.
        /// </summary>
        private void ApplyDefinition(AchievementDefinition definition)
        {
            this.Description = definition.Description ?? "";
            this.IsHidden = definition.IsHidden;
            this.Permission = definition.Permission;

            // A name beginning with '#' is an unlocalised token, not something to show.
            this.Name = string.IsNullOrEmpty(definition.Name) == true ||
                        definition.Name.StartsWith("#", StringComparison.InvariantCulture) == true
                ? definition.Id
                : definition.Name;

            this._IconNormal = string.IsNullOrEmpty(definition.IconNormal) == true ? null : definition.IconNormal;
            this._IconLocked = string.IsNullOrEmpty(definition.IconLocked) == true ? this._IconNormal : definition.IconLocked;
        }

        /// <summary>Discards the pending state, e.g. after a failed store.</summary>
        internal void RevertPending()
        {
            if (this._IsUnlocked == this._IsAchieved)
            {
                return;
            }

            this._IsUnlocked = this._IsAchieved;
            this.ForgetLastOutcome();
            this.Raise(nameof(this.IsUnlocked), nameof(this.IsModified));
            this.RaiseChangeState();
        }

        /// <summary>
        /// A new choice is a new change: what became of the last store no longer describes it. A store
        /// still on its way keeps its state until Steam answers.
        /// </summary>
        private void ForgetLastOutcome()
        {
            if (this._IsStoring == false)
            {
                this._LastOutcome = AchievementChangeState.None;
            }
        }

        private void RaiseChangeState()
        {
            this.Raise(nameof(this.ChangeState), nameof(this.ChangeStateText), nameof(this.ChangeStateDescription));
        }

        public bool Matches(string search)
        {
            if (string.IsNullOrEmpty(search) == true)
            {
                return true;
            }

            return (this.Name != null && this.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (this.Description != null && this.Description.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// Pushes the real state back at a two-way binding that tried to change it.
        /// </summary>
        /// <remarks>
        /// A notification raised inside the setter arrives while the binding is still writing
        /// and gets discarded, so it has to be posted back to the UI thread instead. Using the
        /// synchronization context rather than a dispatcher keeps this assembly free of a
        /// presentation framework.
        /// </remarks>
        private void BounceBinding()
        {
            var context = this._Context;
            if (context == null)
            {
                this.Raise(nameof(this.IsUnlocked));
                return;
            }

            context.Post(_ => this.Raise(nameof(this.IsUnlocked)), null);
        }

        /// <summary>
        /// True while the real name/description are replaced by a generic placeholder:
        /// still hidden in the schema, not yet earned, and nothing has revealed it.
        /// </summary>
        private bool IsObscured => this.IsHidden == true && this._IsAchieved == false && this._ShowSecretDetails == false;

        private string CurrentIconName
        {
            get
            {
                // A hidden achievement's real icon is only shown once earned or revealed;
                // everything else follows the ordinary achieved/locked art.
                var showRealArt = this._IsAchieved == true || (this.IsHidden == true && this._ShowSecretDetails == true);
                return showRealArt == true ? this._IconNormal : this._IconLocked;
            }
        }

        /// <summary>
        /// Also what UI Automation reads out for the achievement's row, so it names it the way
        /// the screen does: a hidden achievement stays hidden until it is revealed or earned.
        /// </summary>
        public override string ToString() => $"{this.DisplayName} ({(this._IsUnlocked ? "unlocked" : "locked")})";
    }
}
