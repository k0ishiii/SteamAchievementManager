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
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Snapshots;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.Threading;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.ViewModels
{
    public enum AchievementFilter
    {
        All,
        Locked,
        Unlocked,
        Hidden,
        UltraRare,
    }

    public enum AchievementSortOrder
    {
        /// <summary>The order the schema declared them in.</summary>
        Default,
        Alphabetical,
        UnlockStatus,
        Rarity,
        HiddenStatus,
    }

    /// <summary>
    /// The manager's screen: the achievement list, the statistics list, and the pending edits
    /// waiting to be committed to Steam.
    /// </summary>
    public sealed class AchievementManagerViewModel : ObservableObject
    {
        private readonly ISteamStatsService _Steam;
        private readonly IDialogService _DialogService;
        private readonly List<AchievementViewModel> _AllAchievements;
        private readonly List<StatViewModel> _AllStatistics;
        private readonly CancellationTokenSource _Shutdown;
        private readonly CancellationToken _ShutdownToken;

        private string _SearchText = "";
        private AchievementFilter _Filter = AchievementFilter.All;
        private AchievementSortOrder _SortOrder = AchievementSortOrder.Default;
        private string _Status = "Retrieving stat information\u2026";
        private bool _IsBusy = true;
        private bool _AllowStatEditing;
        private bool _IsSteamConnected = true;
        private bool _RevealHiddenAchievements;

        private CancellationTokenSource _QueuedStoreCancellation;
        private bool _IsQueuedStoreRunning;
        private int _QueuedStoreCompleted;
        private int _QueuedStoreTotal;

        /// <summary>
        /// Result codes from the Steamworks <c>EResult</c> enum. Only these two carry a meaning
        /// this application can act on: everything else is reported as an unconfirmed store
        /// rather than being given an explanation it cannot stand behind.
        /// </summary>
        private const int _ResultOk = 1;
        private const int _ResultInvalidParameter = 8;

        /// <summary>
        /// The store that has been dispatched and is waiting on Steam's verdict, or null when
        /// nothing is outstanding. Acceptance hangs off this rather than off the dispatch.
        /// </summary>
        private PendingStore _PendingStore;

        /// <summary>
        /// How many <c>StoreStats</c> verdicts are still owed to this view model.
        /// </summary>
        /// <remarks>
        /// Steam attaches no operation identity to a store confirmation -- only an app id, which
        /// every store from this app shares. Counting what is outstanding is therefore the only
        /// correlation available: a confirmation arriving with nothing owed is a redelivery or
        /// belongs to a store already accounted for, and is dropped rather than being applied to
        /// whatever happens to be pending next. Serialising stores (the busy gate keeps a second
        /// one from starting while the first is unconfirmed) is what makes that sufficient.
        /// </remarks>
        private int _StoreConfirmationsExpected;

        /// <summary>
        /// The same count, kept separately for verdicts a queued run is owed.
        /// </summary>
        /// <remarks>
        /// Two buckets rather than one, because a single count could not tell the two apart and
        /// that turned out to be reachable: a queued run's verdict that Steam delivers after the
        /// run has finished would be consumed by whatever ordinary store the user had started in
        /// the meantime, reporting it as stored on the strength of an answer to a different
        /// question. Steam attaches no operation identity, but it does deliver callbacks in
        /// order, so the oldest outstanding bucket is the one a verdict belongs to -- which is
        /// why <see cref="OnUserStatsStored"/> drains this one first.
        /// </remarks>
        private int _QueuedStoreConfirmationsExpected;

        /// <summary>
        /// Set when Steam refused a store this run dispatched, holding the result it refused
        /// with, so a queued store can report it from its own completion path instead of being
        /// interrupted part-way through.
        /// </summary>
        private int? _UnconfirmedStoreResult;

        /// <summary>
        /// Pause between individual unlocks in a queued store, purely so progress is legible
        /// and there is a real window to cancel in -- not a public setting, so it stays a UI
        /// nicety rather than becoming a dial for pacing unlocks to look like they happened
        /// during actual play. Settable internally only, and per-instance, so a test can
        /// shrink it without leaking that into any other test's view model.
        /// </summary>
        private TimeSpan _QueuedStoreDelay = TimeSpan.FromSeconds(1);

        internal TimeSpan QueuedStoreDelayForTesting
        {
            set => this._QueuedStoreDelay = value;
        }

        /// <summary>How often <see cref="PopulateRarityAsync"/> re-checks Steam's cache.
        /// Settable internally only, and per-instance, for the same reason as
        /// <see cref="QueuedStoreDelayForTesting"/>.</summary>
        private TimeSpan _RarityPollInterval = TimeSpan.FromMilliseconds(500);

        internal TimeSpan RarityPollIntervalForTesting
        {
            set => this._RarityPollInterval = value;
        }

        internal const string _DisconnectedMessage =
            "Steam is no longer running. Please launch Steam and restart the application.";

        public AchievementManagerViewModel(ISteamStatsService steam, IDialogService dialogService)
        {
            this._Steam = steam ?? throw new ArgumentNullException(nameof(steam));
            this._DialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this._AllAchievements = new();
            this._AllStatistics = new();
            this._Shutdown = new();
            this._ShutdownToken = this._Shutdown.Token;

            this.Achievements = new();
            this.Statistics = new();

            this._IsSteamConnected = steam.IsConnected;

            this.ReloadCommand = new(this.ReloadAsync, this.CanReachSteam);
            this.StoreCommand = new(this.StoreAsync, () => this.CanReachSteam() && this.IsModified == true);
            this.UnlockAllCommand = new(() => this.SetAll(true), this.CanReachSteam);
            this.LockAllCommand = new(() => this.SetAll(false), this.CanReachSteam);
            this.InvertAllCommand = new(this.InvertAll, this.CanReachSteam);
            this.ResetAllCommand = new(this.ResetAllAsync, this.CanReachSteam);
            // Gated on staged achievements specifically, not on IsModified. A queued store paces
            // achievements one at a time, and the statistics it carries ride along with the first
            // of them; with none staged there is no first item for them to ride on and the run
            // has nothing to pace. Offering the command for a statistics-only edit produced an
            // enabled button that stored nothing and said nothing.
            this.QueuedStoreCommand = new(
                this.RunQueuedStoreAsync,
                () => this.CanReachSteam() && this.ModifiedAchievementCount > 0);
            this.CancelQueuedStoreCommand = new(this.CancelQueuedStore, () => this._IsQueuedStoreRunning == true);
            this.ExportSnapshotCommand = new(this.ExportSnapshotAsync, this.CanExportSnapshot);
            this.ImportSnapshotCommand = new(this.ImportSnapshotAsync, this.CanReachSteam);

            this._Steam.UserStatsReceived += this.OnUserStatsReceived;
            this._Steam.UserStatsStored += this.OnUserStatsStored;
            this._Steam.Disconnected += this.OnSteamDisconnected;
        }

        /// <summary>
        /// Every command here ends in a write to the Steam pipe, so they all share one gate:
        /// not already busy, and still connected.
        /// </summary>
        private bool CanReachSteam() => this.IsBusy == false && this._IsSteamConnected == true;

        public BulkObservableCollection<AchievementViewModel> Achievements { get; }

        public BulkObservableCollection<StatViewModel> Statistics { get; }

        public AsyncRelayCommand ReloadCommand { get; }

        public AsyncRelayCommand StoreCommand { get; }

        public RelayCommand UnlockAllCommand { get; }

        public RelayCommand LockAllCommand { get; }

        public RelayCommand InvertAllCommand { get; }

        public AsyncRelayCommand ResetAllCommand { get; }

        /// <summary>Stores pending achievements one at a time instead of all at once, so a
        /// large batch can be watched or stopped partway through.</summary>
        public AsyncRelayCommand QueuedStoreCommand { get; }

        public RelayCommand CancelQueuedStoreCommand { get; }

        /// <summary>Saves the currently-shown achievement and statistic state to a file.</summary>
        public AsyncRelayCommand ExportSnapshotCommand { get; }

        /// <summary>Loads a snapshot file and stages its values for review before a store.</summary>
        public AsyncRelayCommand ImportSnapshotCommand { get; }

        /// <summary>Raised with a message the shell should show as an error.</summary>
        public event Action<string> ErrorRaised;

        /// <summary>Raised with a message the shell should show as a confirmation.</summary>
        public event Action<string> InfoRaised;

        /// <summary>
        /// Raised when the user tried to change a protected achievement. The shell explains
        /// why nothing happened.
        /// </summary>
        public event Action<AchievementViewModel> ProtectedChangeRejected;

        public string GameName => this._Steam.AppName;

        public uint AppId => this._Steam.AppId;

        public string SearchText
        {
            get => this._SearchText;
            set
            {
                if (this.Set(ref this._SearchText, value ?? "") == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        public AchievementFilter Filter
        {
            get => this._Filter;
            set
            {
                if (this.Set(ref this._Filter, value) == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        public AchievementSortOrder SortOrder
        {
            get => this._SortOrder;
            set
            {
                if (this.Set(ref this._SortOrder, value) == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        /// <summary>
        /// Reveals every hidden achievement's real name, description and icon, in place of
        /// the ordinary hover-to-peek at just one. Toggling this off returns each achievement
        /// that isn't being hovered right now to its normal obscured state.
        /// </summary>
        public bool RevealHiddenAchievements
        {
            get => this._RevealHiddenAchievements;
            set
            {
                if (this.Set(ref this._RevealHiddenAchievements, value) == false)
                {
                    return;
                }

                foreach (var achievement in this._AllAchievements)
                {
                    achievement.ShowSecretDetails = value;
                }
            }
        }

        public bool AllowStatEditing
        {
            get => this._AllowStatEditing;
            set => this.Set(ref this._AllowStatEditing, value);
        }

        /// <summary>True while a queued store is actively working through pending achievements.</summary>
        public bool IsQueuedStoreRunning
        {
            get => this._IsQueuedStoreRunning;
            private set
            {
                if (this.Set(ref this._IsQueuedStoreRunning, value) == true)
                {
                    // One of the two halves IsBusy is derived from, so moving it has to announce
                    // the composed state -- and with it every command gated on being idle --
                    // rather than only this flag's own change.
                    this.RaiseBusyState();
                    this.CancelQueuedStoreCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>How many achievements the current (or most recent) queued store has
        /// finished storing.</summary>
        public int QueuedStoreCompleted
        {
            get => this._QueuedStoreCompleted;
            private set
            {
                if (this.Set(ref this._QueuedStoreCompleted, value) == true)
                {
                    this.Raise(nameof(this.QueuedStoreProgressPercentage));
                }
            }
        }

        /// <summary>How many achievements the current (or most recent) queued store started
        /// with.</summary>
        public int QueuedStoreTotal
        {
            get => this._QueuedStoreTotal;
            private set
            {
                if (this.Set(ref this._QueuedStoreTotal, value) == true)
                {
                    this.Raise(nameof(this.QueuedStoreProgressPercentage));
                }
            }
        }

        public double QueuedStoreProgressPercentage => this._QueuedStoreTotal == 0
            ? 0d
            : 100d * this._QueuedStoreCompleted / this._QueuedStoreTotal;

        public string Status
        {
            get => this._Status;
            private set => this.Set(ref this._Status, value);
        }

        /// <summary>
        /// True while any operation owns the screen -- a load, a store, or a queued store.
        /// </summary>
        /// <remarks>
        /// Composed from one flag per owner rather than kept as a single shared boolean, because
        /// these operations overlap without nesting. A queued store runs across awaits, and a
        /// schema Steam redelivers mid-queue finishes a load underneath it; while both wrote the
        /// same boolean, that load's own "I am done" cleared the queue's busy state too, which
        /// re-enabled Reset All Stats -- irreversible -- with the queue still writing. Deriving
        /// the answer instead means an operation can only ever clear what it set, and makes the
        /// invariant structural rather than a matter of ordering: <see cref="IsQueuedStoreRunning"/>
        /// cannot be true while this is false.
        ///
        /// A store waiting on Steam's verdict is the third owner. It has to hold the screen for
        /// the same reason the queue does: until the confirmation lands, nothing here knows
        /// whether the values were kept, and letting another write start on top of an
        /// unconfirmed one would make the answer unattributable.
        /// </remarks>
        public bool IsBusy => this._IsBusy == true
            || this._IsQueuedStoreRunning == true
            || this._PendingStore != null;

        /// <summary>
        /// Sets the load/store half of <see cref="IsBusy"/>. The queued store owns the other
        /// half, through <see cref="IsQueuedStoreRunning"/>, and is deliberately untouched here.
        /// </summary>
        private void SetBusy(bool value)
        {
            if (this._IsBusy == value)
            {
                return;
            }

            this._IsBusy = value;
            this.RaiseBusyState();
        }

        /// <summary>
        /// Announces the composed busy state and re-evaluates every command gated on it. Shared
        /// by both owners, so neither has to know the other exists.
        /// </summary>
        private void RaiseBusyState()
        {
            this.Raise(nameof(this.IsBusy));
            this.RaiseCommandStates();

            // An empty list means nothing until the load that would have filled it is over.
            this.RaiseEmptyState();
        }

        public int UnlockedCount => this._AllAchievements.Count(a => a.IsUnlocked);

        public int AchievementCount => this._AllAchievements.Count;

        public int StatisticCount => this._AllStatistics.Count;

        public double CompletionPercentage => this._AllAchievements.Count == 0
            ? 0d
            : 100d * this.UnlockedCount / this._AllAchievements.Count;

        public string CompletionText => this._AllAchievements.Count == 0
            ? "No achievements"
            : _($"{this.UnlockedCount} of {this._AllAchievements.Count} unlocked");

        public int ModifiedAchievementCount => this._AllAchievements.Count(a => a.IsModified);

        public int ModifiedStatisticCount => this._AllStatistics.Count(s => s.IsModified);

        /// <summary>
        /// Achievements and statistics together, for a status chip that should not read "0
        /// pending" while a statistic edit is what is actually staged.
        /// </summary>
        public int ModifiedCount => this.ModifiedAchievementCount + this.ModifiedStatisticCount;

        public bool IsModified => this.ModifiedAchievementCount > 0 || this.ModifiedStatisticCount > 0;

        public bool HasValidationErrors => this._AllStatistics.Any(s => s.HasError);

        /// <summary>
        /// True while the achievement list has nothing in it and nothing is on its way. A load
        /// in flight is deliberately excluded: an empty list mid-load is not a result yet, and
        /// saying "no achievements" before Steam has answered would be wrong every time.
        /// </summary>
        public bool IsAchievementListEmpty => this.IsBusy == false && this.Achievements.Count == 0;

        /// <summary>Twin of <see cref="IsAchievementListEmpty"/> for the statistics list.</summary>
        public bool IsStatisticListEmpty => this.IsBusy == false && this.Statistics.Count == 0;

        /// <summary>
        /// True while the first load for this app is still running. Deliberately keyed on the
        /// master list rather than the filtered one: a queued store also raises
        /// <see cref="IsBusy"/>, and a search typed during one must still read as a search that
        /// matched nothing rather than turning back into a spinner.
        /// </summary>
        public bool IsAchievementListLoading => this.IsBusy == true && this._AllAchievements.Count == 0;

        /// <summary>Twin of <see cref="IsAchievementListLoading"/> for the statistics list.</summary>
        public bool IsStatisticListLoading => this.IsBusy == true && this._AllStatistics.Count == 0;

        /// <summary>
        /// Headline for an empty achievement list. There are two entirely different reasons a
        /// list can be empty, and telling the user the wrong one sends them looking for a
        /// problem that is not there.
        /// </summary>
        public string AchievementsEmptyTitle => this._AllAchievements.Count == 0
            ? "This game has no achievements"
            : "No achievements match";

        /// <summary>What to actually do about it, naming the control that would fix it.</summary>
        public string AchievementsEmptyDetail
        {
            get
            {
                if (this._AllAchievements.Count == 0)
                {
                    return "Steam lists none for this app, so there is nothing here to unlock or lock.";
                }

                var hasSearch = string.IsNullOrWhiteSpace(this._SearchText) == false;
                var hasFilter = this._Filter != AchievementFilter.All;

                if (hasSearch == true && hasFilter == true)
                {
                    return _($"None of the {this._AllAchievements.Count} achievements match both the search and the current filter. Clear one of the two.");
                }

                if (hasSearch == true)
                {
                    return _($"None of the {this._AllAchievements.Count} achievements match \u201c{this._SearchText}\u201d. Press Esc to clear the search.");
                }

                return "Every achievement is excluded by the current filter. Choose All to bring them back.";
            }
        }

        /// <summary>Headline for an empty statistics list.</summary>
        public string StatisticsEmptyTitle => this._AllStatistics.Count == 0
            ? "This game has no statistics"
            : "No statistics match";

        /// <summary>What to do about an empty statistics list.</summary>
        public string StatisticsEmptyDetail
        {
            get
            {
                if (this._AllStatistics.Count == 0)
                {
                    return "Steam lists none for this app, so there is nothing here to read or edit.";
                }

                if (string.IsNullOrWhiteSpace(this._SearchText) == false)
                {
                    return _($"None of the {this._AllStatistics.Count} statistics match \u201c{this._SearchText}\u201d. Press Esc to clear the search.");
                }

                return "Every statistic is excluded by the current search.";
            }
        }

        /// <summary>
        /// Announces the empty-state surface. Both the contents of the lists and the busy flag
        /// feed it, so it is raised from each of them rather than from one place.
        /// </summary>
        private void RaiseEmptyState()
        {
            this.Raise(
                nameof(this.IsAchievementListEmpty),
                nameof(this.IsAchievementListLoading),
                nameof(this.AchievementsEmptyTitle),
                nameof(this.AchievementsEmptyDetail),
                nameof(this.IsStatisticListEmpty),
                nameof(this.IsStatisticListLoading),
                nameof(this.StatisticsEmptyTitle),
                nameof(this.StatisticsEmptyDetail));
        }

        /// <summary>
        /// False once Steam has gone away. Every command that reaches the pipe is gated on
        /// this, so nothing is written to a dead connection.
        /// </summary>
        public bool IsSteamConnected
        {
            get => this._IsSteamConnected;
            private set
            {
                if (this.Set(ref this._IsSteamConnected, value) == false)
                {
                    return;
                }

                this.Raise(nameof(this.IsSteamDisconnected));
                this.RaiseCommandStates();
            }
        }

        /// <summary>Convenience inverse, so the banner can bind without a converter.</summary>
        public bool IsSteamDisconnected => this._IsSteamConnected == false;

        public string DisconnectedMessage => _DisconnectedMessage;

        /// <summary>The SteamID64 of the currently signed-in Steam account.</summary>
        public ulong ActiveSteamId => this._Steam.ActiveSteamId;

        /// <summary>Formatted twin of <see cref="ActiveSteamId"/>, for direct display.</summary>
        public string ActiveSteamIdText => this.ActiveSteamId.ToString(CultureInfo.InvariantCulture);

        /// <summary>The currently signed-in account's persona name, or null if unknown.</summary>
        public string ActivePersonaName => this._Steam.ActivePersonaName;

        /// <summary>The persona name when known, otherwise the SteamID64 -- the badge always has something to show.</summary>
        public string ActiveAccountDisplayName => string.IsNullOrEmpty(this.ActivePersonaName) == false
            ? this.ActivePersonaName
            : this.ActiveSteamIdText;

        /// <summary>Path to the currently signed-in account's locally-cached avatar image, or null.</summary>
        public string ActiveAvatarFilePath => this._Steam.ActiveAvatarFilePath;

        /// <summary>CDN address to try when no local avatar file resolved.</summary>
        public Uri ActiveAvatarFallbackUri => this._Steam.ActiveAvatarFallbackUri;

        /// <summary>Asks Steam for the current stats. The reply arrives on a callback.</summary>
        public void BeginLoad()
        {
            this.SetBusy(true);
            this.Status = "Retrieving stat information\u2026";

            if (this._Steam.RequestUserStats() == false)
            {
                this.SetBusy(false);
                this.Status = "Failed to request stats.";
                this.ErrorRaised?.Invoke("Failed to request stats from Steam.");
            }
        }

        public void RunCallbacks()
        {
            this._Steam.RunCallbacks();
        }

        private void OnSteamDisconnected()
        {
            // A store still waiting on a verdict will never get one now. Abandoning it is what
            // keeps the screen from sitting on "Saving..." for the rest of the session; saying
            // it was not confirmed is the only honest reading, since the values may or may not
            // have reached Steam before the pipe went away.
            var wasAwaitingConfirmation = this._PendingStore != null;
            this._PendingStore = null;
            this._StoreConfirmationsExpected = 0;
            this._QueuedStoreConfirmationsExpected = 0;
            this._UnconfirmedStoreResult = null;

            this.IsSteamConnected = false;
            this.SetBusy(false);

            // Clearing the pending store above changes the composed busy state, and nothing else
            // here announces that: SetBusy only raises when its own half moves, and by this point
            // Store has already released it. Without this the busy indicator bound to IsBusy
            // would stay on screen for the rest of the session.
            this.RaiseBusyState();

            this.Status = _DisconnectedMessage;

            if (wasAwaitingConfirmation == true)
            {
                this.ErrorRaised?.Invoke(
                    "Steam disconnected before confirming the last store, so it may not have been saved.");
            }
        }

        public void Shutdown()
        {
            this._Steam.UserStatsReceived -= this.OnUserStatsReceived;
            this._Steam.UserStatsStored -= this.OnUserStatsStored;
            this._Steam.Disconnected -= this.OnSteamDisconnected;

            // A store still waiting on Steam's verdict is abandoned rather than completed:
            // nothing on the way out may claim a persistence this view model never had
            // confirmed.
            this._PendingStore = null;
            this._StoreConfirmationsExpected = 0;
            this._QueuedStoreConfirmationsExpected = 0;
            this._UnconfirmedStoreResult = null;

            // Cancel, but do not dispose: loads that are still unwinding keep observing the
            // token, and tearing it down here would only trade cancellation for a fault.
            //
            // An in-flight queued store observes this token too, through the linked source
            // RunQueuedStoreAsync creates, so cancelling here is what stops the queue from
            // starting any further item. The distinction that matters: an item already being
            // written finishes -- its SetAchievement and the StoreStats that commits it are one
            // unit, and abandoning it between the two would leave Steam holding a set-but-
            // unstored value -- but no new item is ever scheduled after this point.
            this._Shutdown.Cancel();
        }

        private Task ReloadAsync()
        {
            this.BeginLoad();
            return Task.CompletedTask;
        }

        /// <remarks>
        /// Deliberately without a generation token. Two redeliveries close together do produce
        /// two overlapping loads, and the later-finishing one wins -- but both read the same
        /// file for the same app, so the only way their results can differ is if Steam's
        /// language changed between them, and then the difference is display text that the next
        /// load corrects anyway. Adding sequencing machinery for that would be paying for a
        /// lifecycle this application does not actually have: nothing in either shell changes
        /// the language, and <see cref="Load"/> is already written to survive an unsolicited
        /// redelivery, pending edits and all.
        /// </remarks>
        private void OnUserStatsReceived(int result)
        {
            this.HandleUserStatsAsync(result).Forget();
        }

        private async Task HandleUserStatsAsync(int result)
        {
            if (result != 1)
            {
                this.SetBusy(false);
                this.Status = _($"Error while retrieving stats: {TranslateError(result)}");
                return;
            }

            this.Status = "Loading schema\u2026";

            UserGameStatsSchema schema;
            try
            {
                schema = await UserGameStatsSchema
                    .LoadAsync(this._Steam.InstallPath, this._Steam.AppId, this._Steam.CurrentLanguage, this._ShutdownToken)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                this.SetBusy(false);
                this.Status = "Failed to load schema.";
                this.ErrorRaised?.Invoke("Error while reading the stats schema:\n" + e.Message);
                return;
            }

            if (this._ShutdownToken.IsCancellationRequested == true)
            {
                return;
            }

            if (schema == null)
            {
                this.SetBusy(false);
                this.Status = "Failed to load schema.";
                return;
            }

            try
            {
                // Load sets IsBusy false and reports the resulting count itself, on every
                // path that reaches it -- including a direct call from outside this method.
                this.Load(schema);
            }
            catch (Exception e)
            {
                this.SetBusy(false);
                this.Status = "Error when handling stats retrieval.";
                this.ErrorRaised?.Invoke("Error when handling stats retrieval:\n" + e.Message);
            }
        }

        /// <summary>
        /// Replaces the achievement and statistic lists from a schema, reading each current
        /// value back from Steam. Separated from the load so a schema obtained any other way
        /// can drive the same screen.
        /// </summary>
        /// <remarks>
        /// Steam can redeliver <c>UserStatsReceived</c> on its own schedule, not only in
        /// response to a request this view model made, so a reload can arrive while the user
        /// still has edits pending. Rather than rebuilding every view model from scratch and
        /// restoring pending state onto the replacements, an existing instance is looked up by
        /// id and refreshed in place when the schema still has a matching entry -- its pending
        /// edit, never having been touched, survives on its own. Only an id that is new this
        /// schema gets a freshly constructed view model; one that dropped out of the schema is
        /// simply left behind, already unsubscribed below, for the garbage collector.
        ///
        /// An id the schema declares more than once is taken from its first declaration only,
        /// which is how Steam's own key-values reader resolves a repeat. Admitting both used to
        /// put two rows on screen for what Steam treats as one achievement -- each with its own
        /// pending state, the later write silently winning -- and made an import fail outright
        /// the moment it tried to index them by id.
        /// </remarks>
        public void Load(UserGameStatsSchema schema)
        {
            var loadedAchievementIds = new HashSet<string>(StringComparer.Ordinal);
            var loadedStatisticIds = new HashSet<string>(StringComparer.Ordinal);

            var previousAchievements = new Dictionary<string, AchievementViewModel>(StringComparer.Ordinal);
            foreach (var achievement in this._AllAchievements)
            {
                achievement.Changed -= this.OnAchievementChanged;
                achievement.ProtectedChangeRejected -= this.OnProtectedChangeRejected;
                previousAchievements[achievement.Id] = achievement;
            }

            var previousStatistics = new Dictionary<string, StatViewModel>(StringComparer.Ordinal);
            foreach (var statistic in this._AllStatistics)
            {
                statistic.Changed -= this.OnStatisticChanged;
                previousStatistics[statistic.Id] = statistic;
            }

            this._AllAchievements.Clear();
            this._AllStatistics.Clear();

            foreach (var definition in schema.Achievements)
            {
                if (string.IsNullOrEmpty(definition.Id) == true || loadedAchievementIds.Add(definition.Id) == false)
                {
                    continue;
                }

                if (this._Steam.TryGetAchievement(definition.Id, out var isAchieved, out var unlockTime) == false)
                {
                    continue;
                }

                AchievementViewModel achievement;
                if (previousAchievements.Remove(definition.Id, out var existing) == true)
                {
                    existing.RefreshStoredState(definition, isAchieved, unlockTime);
                    achievement = existing;
                }
                else
                {
                    achievement = new(this._Steam.AppId, definition, isAchieved, unlockTime)
                    {
                        ShowSecretDetails = this._RevealHiddenAchievements,
                    };
                }

                achievement.Changed += this.OnAchievementChanged;
                achievement.ProtectedChangeRejected += this.OnProtectedChangeRejected;
                this._AllAchievements.Add(achievement);
            }

            foreach (var definition in schema.Stats)
            {
                if (string.IsNullOrEmpty(definition.Id) == true || loadedStatisticIds.Add(definition.Id) == false)
                {
                    continue;
                }

                StatViewModel statistic = null;
                if (definition is IntegerStatDefinition integerDefinition)
                {
                    if (this._Steam.TryGetIntegerStat(integerDefinition.Id, out var value) == true)
                    {
                        if (previousStatistics.Remove(integerDefinition.Id, out var existing) == true &&
                            existing is IntegerStatViewModel existingInteger)
                        {
                            existingInteger.RefreshOriginalValue(integerDefinition, value);
                            statistic = existingInteger;
                        }
                        else
                        {
                            statistic = new IntegerStatViewModel(integerDefinition, value);
                        }
                    }
                }
                else if (definition is FloatStatDefinition floatDefinition)
                {
                    if (this._Steam.TryGetFloatStat(floatDefinition.Id, out var value) == true)
                    {
                        if (previousStatistics.Remove(floatDefinition.Id, out var existing) == true &&
                            existing is FloatStatViewModel existingFloat)
                        {
                            existingFloat.RefreshOriginalValue(floatDefinition, value);
                            statistic = existingFloat;
                        }
                        else
                        {
                            statistic = new FloatStatViewModel(floatDefinition, value);
                        }
                    }
                }

                if (statistic == null)
                {
                    continue;
                }

                statistic.Changed += this.OnStatisticChanged;
                this._AllStatistics.Add(statistic);
            }

            this.Statistics.ReplaceAll(this._AllStatistics);

            this.ApplyFilter();
            this.RaiseTotals();

            // Having data is what ends the wait, whichever route the schema arrived by.
            this.SetBusy(false);
            this.UpdateStatus();

            this.BeginPopulatingRarity();
        }

        /// <summary>
        /// Kicks off (or resumes) filling in every achievement's global rarity, unless every
        /// one loaded already has a value -- a redelivered schema does not need this asked
        /// for again, since a reused instance keeps whatever rarity it already resolved.
        /// </summary>
        private void BeginPopulatingRarity()
        {
            if (this._AllAchievements.Any(a => a.RarityPercentage.HasValue == false) == false)
            {
                return;
            }

            this.PopulateRarityAsync().Forget();
        }

        /// <summary>
        /// Asks Steam to compute global unlock percentages for this app, then polls for the
        /// result rather than correlating its call result -- see the remarks on
        /// <c>SteamUserStats013.RequestGlobalAchievementPercentages</c>. Steam typically
        /// answers within a second or two; this gives up quietly after a bounded number of
        /// attempts rather than polling forever, leaving <see cref="AchievementViewModel.RarityPercentage"/>
        /// null for whatever never resolved.
        /// </summary>
        private async Task PopulateRarityAsync()
        {
            const int maximumAttempts = 10;
            var interval = this._RarityPollInterval;

            this._Steam.RequestGlobalAchievementPercentages();

            try
            {
                for (var attempt = 0; attempt < maximumAttempts; attempt++)
                {
                    await Task.Delay(interval, this._ShutdownToken).ConfigureAwait(true);

                    var stillMissing = false;
                    var resolvedAny = false;
                    foreach (var achievement in this._AllAchievements)
                    {
                        if (achievement.RarityPercentage.HasValue == true)
                        {
                            continue;
                        }

                        if (this._Steam.TryGetGlobalAchievementPercentage(achievement.Id, out var percentage) == true)
                        {
                            achievement.RarityPercentage = percentage;
                            resolvedAny = true;
                        }
                        else
                        {
                            stillMissing = true;
                        }
                    }

                    // The rarity sort and the ultra-rare filter both depend on values that
                    // just changed out from under whatever view was already showing.
                    if (resolvedAny == true &&
                        (this._SortOrder == AchievementSortOrder.Rarity || this._Filter == AchievementFilter.UltraRare))
                    {
                        this.ApplyFilter();
                    }

                    if (stillMissing == false)
                    {
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void ApplyFilter()
        {
            var search = this._SearchText;
            var filter = this._Filter;

            var achievements = this._AllAchievements.Where(achievement =>
            {
                var wanted = filter switch
                {
                    AchievementFilter.Locked => achievement.IsUnlocked == false,
                    AchievementFilter.Unlocked => achievement.IsUnlocked == true,
                    AchievementFilter.Hidden => achievement.IsHidden == true,
                    AchievementFilter.UltraRare => achievement.IsUltraRare == true,
                    _ => true,
                };
                return wanted == true && achievement.Matches(search) == true;
            });
            this.Achievements.ReplaceAll(this.ApplySortOrder(achievements));

            var statistics = this._AllStatistics.Where(statistic => statistic.Matches(search) == true);
            this.Statistics.ReplaceAll(statistics);

            // Both lists just changed shape, and the empty-state copy names the search text and
            // the filter that produced them, so it has to be re-read here and not only on load.
            this.RaiseEmptyState();

            // A load still in flight has its own progress text to show; this only takes over
            // once there is a finished list for the count to describe.
            if (this.IsBusy == false)
            {
                this.UpdateStatus();
            }
        }

        /// <summary>
        /// Orders a filtered achievement sequence per <see cref="SortOrder"/>. Sorting only
        /// ever reorders this presentation-side sequence; the pending state on each
        /// achievement, and the master list it was drawn from, are untouched either way.
        /// </summary>
        private IEnumerable<AchievementViewModel> ApplySortOrder(IEnumerable<AchievementViewModel> achievements)
        {
            return this._SortOrder switch
            {
                AchievementSortOrder.Alphabetical => achievements
                    .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),

                // Locked first, so what is left to do surfaces above what is already done.
                AchievementSortOrder.UnlockStatus => achievements
                    .OrderBy(a => a.IsUnlocked == true)
                    .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),

                // Rarest (lowest percentage) first; an achievement rarity hasn't loaded for
                // yet sorts after every achievement whose rarity is actually known.
                AchievementSortOrder.Rarity => achievements
                    .OrderBy(a => a.RarityPercentage.HasValue == false)
                    .ThenBy(a => a.RarityPercentage ?? double.MaxValue)
                    .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),

                // Hidden achievements first, surfacing the secrets there are left to
                // investigate (or reveal) above the ones with nothing to hide.
                AchievementSortOrder.HiddenStatus => achievements
                    .OrderBy(a => a.IsHidden == false)
                    .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),

                _ => achievements,
            };
        }

        /// <summary>
        /// Reports how many of the loaded achievements the current search and filter are
        /// actually showing, mirroring the picker's own idle status.
        /// </summary>
        private void UpdateStatus()
        {
            if (this._IsSteamConnected == false)
            {
                // A lost connection outranks any count; filtering must not overwrite it.
                this.Status = _DisconnectedMessage;
                return;
            }

            if (this._IsQueuedStoreRunning == true)
            {
                // A queued store narrates its own progress item by item. A schema Steam
                // redelivers mid-queue finishes a load underneath it, and that load reporting
                // an idle count here would replace "Stored 3 of 50..." with a line implying
                // nothing is happening. The queue clears this flag before its own final
                // UpdateStatus, so the idle count still lands once it is genuinely done.
                return;
            }

            this.Status = this._AllAchievements.Count == 0
                ? "No achievements found."
                : _($"Showing {this.Achievements.Count:N0} of {this._AllAchievements.Count:N0} achievements.");
        }

        private void SetAll(bool unlocked)
        {
            var changed = false;
            foreach (var achievement in this.Achievements)
            {
                changed |= achievement.TrySetUnlocked(unlocked);
            }

            if (changed == true)
            {
                this.AfterAchievementChange();
            }
        }

        private void InvertAll()
        {
            var changed = false;
            foreach (var achievement in this.Achievements)
            {
                changed |= achievement.TrySetUnlocked(achievement.IsUnlocked == false);
            }

            if (changed == true)
            {
                this.AfterAchievementChange();
            }
        }

        private Task StoreAsync()
        {
            // The Steam calls behind a store all belong to the UI thread, so there is nothing
            // to await here; the command is asynchronous so the button can disable itself
            // while it runs.
            this.Store();
            return Task.CompletedTask;
        }

        private void Store()
        {
            if (this.HasValidationErrors == true)
            {
                this.ErrorRaised?.Invoke("Some statistics have invalid values. Fix them before storing.");
                return;
            }

            this.SetBusy(true);
            try
            {
                var achievements = this._AllAchievements.Where(a => a.IsModified).ToList();
                for (var i = 0; i < achievements.Count; i++)
                {
                    var achievement = achievements[i];
                    if (this._Steam.SetAchievement(achievement.Id, achievement.IsUnlocked) == true)
                    {
                        continue;
                    }

                    this.ErrorRaised?.Invoke(
                        _($"An error occurred while setting the state for {achievement.Id}, aborting store."));
                    this.RollBackStaged(achievements.Take(i), Enumerable.Empty<StatViewModel>());
                    this.RevertPending();
                    return;
                }

                var statistics = this._AllStatistics.Where(s => s.IsModified).ToList();
                for (var i = 0; i < statistics.Count; i++)
                {
                    var statistic = statistics[i];
                    if (statistic.Store(this._Steam) == true)
                    {
                        continue;
                    }

                    this.ErrorRaised?.Invoke(
                        _($"An error occurred while setting the value for {statistic.Id}, aborting store."));
                    this.RollBackStaged(achievements, statistics.Take(i));
                    this.RevertPending();
                    return;
                }

                // Recorded before the request rather than after it. Steam's verdict can arrive
                // on the very next callback pump, and a confirmation that landed before this
                // view model knew what it was confirming would be dropped as unsolicited.
                this._PendingStore = new(achievements, statistics);
                this._StoreConfirmationsExpected++;
                this.RaiseBusyState();

                if (this._Steam.StoreStats() == false)
                {
                    // Nothing was dispatched, so no verdict is coming for it. This is the one
                    // path that is genuinely settled synchronously -- but everything set above is
                    // still sitting in Steam's local copy, waiting for the next store to commit.
                    this._StoreConfirmationsExpected--;
                    this._PendingStore = null;
                    this.ErrorRaised?.Invoke("An error occurred while storing, aborting.");
                    this.RollBackStaged(achievements, statistics);
                    this.RevertPending();
                    return;
                }

                // Nothing is accepted here. The values are with Steam, not yet kept by it;
                // OnUserStatsStored is what decides which of those two this turns out to be.
                if (this._PendingStore != null)
                {
                    this.Status = _($"Saving {achievements.Count} achievements and {statistics.Count} statistics\u2026");
                }
            }
            finally
            {
                this.SetBusy(false);
            }
        }

        /// <summary>
        /// Steam's verdict on a store this view model dispatched.
        /// </summary>
        /// <remarks>
        /// This is the answer <c>StoreStats</c>'s own return value never carried. Steam reports
        /// one result for the whole store rather than one per value, so nothing here can say
        /// which value it disliked -- the wording stays at the level Steam actually answers at.
        /// </remarks>
        private void OnUserStatsStored(int result)
        {
            // Oldest outstanding bucket first. Steam attaches no operation identity to a verdict,
            // but it does deliver callbacks in order, so a queued run's outstanding verdicts are
            // ahead of any store started after it -- and must not be spent settling one.
            if (this._QueuedStoreConfirmationsExpected > 0)
            {
                this._QueuedStoreConfirmationsExpected--;
                this.HandleQueuedStoreConfirmation(result);
                return;
            }

            if (this._StoreConfirmationsExpected > 0)
            {
                this._StoreConfirmationsExpected--;
                this.HandleStoreConfirmation(result);
                return;
            }

            // Nothing outstanding. Either Steam redelivered a verdict, or this one belongs to
            // something already accounted for. Dropping it is what keeps a duplicate from
            // reporting success twice, and what stops an old verdict from being banked to settle
            // a store that has not been dispatched yet.
        }

        /// <summary>Steam's verdict on one item a queued run dispatched.</summary>
        private void HandleQueuedStoreConfirmation(int result)
        {
            if (result == _ResultOk)
            {
                // The run narrates its own progress and has already accepted each item it got
                // through; a successful verdict adds nothing to that.
                return;
            }

            this._UnconfirmedStoreResult = result;

            if (this._IsQueuedStoreRunning == true)
            {
                // Reported from the run's own completion path rather than cutting across a run
                // that is still going.
                return;
            }

            // The run has already finished and reported. A refusal arriving only now still has
            // to be surfaced, and still has to correct what the run provisionally accepted.
            this.ReportStoreNotConfirmed(result);
        }

        /// <summary>Steam's verdict on the ordinary store waiting for it.</summary>
        private void HandleStoreConfirmation(int result)
        {
            var pending = this._PendingStore;
            this._PendingStore = null;

            if (result == _ResultOk)
            {
                if (pending == null)
                {
                    this.RaiseBusyState();
                    return;
                }

                var now = DateTime.Now;
                foreach (var achievement in pending.Achievements)
                {
                    achievement.AcceptPending(achievement.IsUnlocked == true ? now : null);
                }

                foreach (var statistic in pending.Statistics)
                {
                    statistic.AcceptPending();
                }

                this.RaiseTotals();
                this.RaiseBusyState();
                this.InfoRaised?.Invoke(
                    _($"Stored {pending.Achievements.Count} achievements and {pending.Statistics.Count} statistics."));
                this.UpdateStatus();
                return;
            }

            // Refused, or answered with something this application cannot interpret. Either way
            // the values were not kept, so nothing is accepted and the edits stay staged --
            // discarding what the user typed would lose work Steam never took.
            this.RaiseBusyState();
            this.ReportStoreNotConfirmed(result);
        }

        /// <summary>
        /// Reports a store Steam did not confirm, and re-reads what Steam actually holds.
        /// </summary>
        /// <remarks>
        /// The reload is part of handling a rejection rather than a courtesy: on an
        /// invalid-parameter result Steam has already rolled the offending values back and sent
        /// fresh ones down, and the Steamworks contract is explicit that the client is expected
        /// to re-read to stay in sync. Any other non-success result means the outcome is simply
        /// unknown, which is what gets said -- no result code is given an explanation this
        /// application cannot stand behind.
        /// </remarks>
        private void ReportStoreNotConfirmed(int result)
        {
            this._UnconfirmedStoreResult = null;

            this.ErrorRaised?.Invoke(result == _ResultInvalidParameter
                ? "Steam rejected the store: one or more values broke a limit set by the game, or " +
                  "were out of date. Steam has restored its own values; your changes are still pending."
                : "Steam did not confirm the store, so the changes may not have been saved. Reloading.");

            this.BeginLoad();
        }

        /// <summary>
        /// What one <see cref="Store"/> sent and is waiting on Steam to confirm, held because
        /// acceptance now happens when the verdict arrives rather than when the request goes out.
        /// </summary>
        private sealed class PendingStore
        {
            public PendingStore(List<AchievementViewModel> achievements, List<StatViewModel> statistics)
            {
                this.Achievements = achievements;
                this.Statistics = statistics;
            }

            public List<AchievementViewModel> Achievements { get; }

            public List<StatViewModel> Statistics { get; }
        }

        /// <summary>
        /// Stores every pending achievement one at a time instead of in a single batch, so a
        /// large set of changes is never all-or-nothing: each achievement is fully committed
        /// (set, then stored) before the next one starts, and the whole thing can be stopped
        /// partway through without losing whatever already went through.
        /// </summary>
        /// <remarks>
        /// Statistics are not part of this: they store as an ordinary batch alongside the
        /// first achievement, since staging them one at a time has no comparable benefit.
        /// </remarks>
        private async Task RunQueuedStoreAsync()
        {
            if (this.HasValidationErrors == true)
            {
                this.ErrorRaised?.Invoke("Some statistics have invalid values. Fix them before storing.");
                return;
            }

            var achievements = this._AllAchievements.Where(a => a.IsModified == true).ToList();
            if (achievements.Count == 0)
            {
                return;
            }

            // Linked to the shutdown token rather than standalone: closing the window cancels
            // _Shutdown, and a queue watching only its own source would go on scheduling writes
            // against a service the shell is already tearing down. Linking also covers a queue
            // started after shutdown -- the linked source is then created already-cancelled, so
            // the loop below stops at its very first check.
            this._QueuedStoreCancellation = CancellationTokenSource.CreateLinkedTokenSource(this._ShutdownToken);
            var token = this._QueuedStoreCancellation.Token;

            this.SetBusy(true);
            this.IsQueuedStoreRunning = true;
            this.QueuedStoreTotal = achievements.Count;
            this.QueuedStoreCompleted = 0;

            var stored = 0;
            try
            {
                var statistics = this._AllStatistics.Where(s => s.IsModified == true).ToList();

                for (var i = 0; i < achievements.Count; i++)
                {
                    if (token.IsCancellationRequested == true)
                    {
                        break;
                    }

                    var achievement = achievements[i];
                    this.Status = _($"Storing {i + 1} of {achievements.Count}: {achievement.Name}\u2026");

                    if (this._Steam.SetAchievement(achievement.Id, achievement.IsUnlocked) == false)
                    {
                        this.ErrorRaised?.Invoke(
                            _($"An error occurred while setting the state for {achievement.Id}, stopping the queue."));
                        break;
                    }

                    // The first item also carries any pending statistics, so they are not
                    // silently dropped by a queue that only ever iterates achievements.
                    var statisticsSet = 0;
                    var statisticsFailed = false;
                    if (i == 0)
                    {
                        foreach (var statistic in statistics)
                        {
                            if (statistic.Store(this._Steam) == true)
                            {
                                statisticsSet++;
                                continue;
                            }

                            this.ErrorRaised?.Invoke(
                                _($"An error occurred while setting the value for {statistic.Id}, stopping the queue."));
                            statisticsFailed = true;
                            break;
                        }
                    }

                    if (statisticsFailed == true)
                    {
                        // This item's achievement, and whatever statistics went through before
                        // the one that failed, are set but will now never be stored by this run.
                        this.RollBackStaged(new[] { achievement }, statistics.Take(statisticsSet));
                        break;
                    }

                    // Each item's store earns its own verdict from Steam. The queue does not wait
                    // for it -- its pacing and per-item commitment are unchanged -- but the
                    // confirmation is accounted for, so a refusal is noticed instead of landing
                    // on a view model that is not expecting anything.
                    this._QueuedStoreConfirmationsExpected++;
                    if (this._Steam.StoreStats() == false)
                    {
                        this._QueuedStoreConfirmationsExpected--;
                        this.ErrorRaised?.Invoke("An error occurred while storing, stopping the queue.");
                        this.RollBackStaged(new[] { achievement }, statistics.Take(statisticsSet));
                        break;
                    }

                    var now = DateTime.Now;
                    achievement.AcceptPending(achievement.IsUnlocked == true ? now : null);
                    if (i == 0)
                    {
                        foreach (var statistic in statistics)
                        {
                            statistic.AcceptPending();
                        }
                    }

                    stored = i + 1;
                    this.QueuedStoreCompleted = stored;
                    this.RaiseTotals();

                    if (i < achievements.Count - 1)
                    {
                        var remaining = achievements.Count - stored;
                        this.Status = _($"Stored {stored} of {achievements.Count}. {remaining} more queued\u2026");

                        try
                        {
                            await Task.Delay(this._QueuedStoreDelay, token).ConfigureAwait(true);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }

            }
            finally
            {
                this.SetBusy(false);
                this.IsQueuedStoreRunning = false;
                this._QueuedStoreCancellation?.Dispose();
                this._QueuedStoreCancellation = null;
                this.UpdateStatus();
            }

            // Reported after the run has finished rather than inside it, so that a rejection's
            // reload is not immediately overwritten by the completion status above.
            if (this._UnconfirmedStoreResult.HasValue == true)
            {
                // Steam refused at least one of the stores this run dispatched. It answers per
                // store, not per achievement, so there is no honest way to name which item --
                // and no way to go on claiming the run stored what it sent.
                this.ReportStoreNotConfirmed(this._UnconfirmedStoreResult.Value);
                return;
            }

            this.InfoRaised?.Invoke(stored == achievements.Count
                ? _($"Stored {stored} of {achievements.Count} achievements.")
                : _($"Queued store stopped after {stored} of {achievements.Count} achievements."));
        }

        private void CancelQueuedStore()
        {
            this._QueuedStoreCancellation?.Cancel();
        }

        /// <summary>
        /// Captures the achievement and statistic state currently shown -- including whatever
        /// is only staged, not yet stored -- as a portable snapshot. An achievement's recorded
        /// state is its pending <see cref="AchievementViewModel.IsUnlocked"/> rather than its
        /// last-stored <see cref="AchievementViewModel.IsAchieved"/>, so a snapshot taken with
        /// edits still pending captures what the user is looking at, not only what Steam has
        /// confirmed; a statistic's recorded value is likewise its pending value.
        /// </summary>
        internal GameSnapshot BuildSnapshot()
        {
            return new GameSnapshot
            {
                AppId = this.AppId,
                Timestamp = DateTime.UtcNow,
                Achievements = this._AllAchievements
                    .Select(a => new AchievementSnapshotEntry
                    {
                        Id = a.Id,
                        IsAchieved = a.IsUnlocked,
                        UnlockTime = a.UnlockTime,
                    })
                    .ToList(),
                Statistics = this._AllStatistics
                    .Select(s => new StatisticSnapshotEntry { Id = s.Id, Value = ReadStatValue(s) })
                    .ToList(),
            };
        }

        private static double ReadStatValue(StatViewModel statistic) => statistic switch
        {
            IntegerStatViewModel integer => integer.Value,
            FloatStatViewModel floatStat => floatStat.Value,
            _ => 0d,
        };

        /// <summary>
        /// Applies an imported snapshot as staged pending edits -- exactly as if the user had
        /// set each matching achievement and statistic by hand -- so nothing reaches Steam
        /// until an ordinary store. A snapshot recorded for a different app is refused outright,
        /// since none of its ids can be assumed to mean anything against this app's schema. An
        /// id the snapshot mentions that the loaded schema does not have is simply skipped, the
        /// same way a bulk operation already skips a protected achievement.
        /// </summary>
        /// <remarks>
        /// A snapshot's recorded <see cref="AchievementSnapshotEntry.UnlockTime"/> is never
        /// applied here: this application only ever sets an unlock time at the moment of an
        /// actual store (see <see cref="Store"/>), and importing is not an exception to that.
        /// </remarks>
        internal bool TryApplySnapshot(GameSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            if (snapshot.AppId != this.AppId)
            {
                this.ErrorRaised?.Invoke(
                    _($"This snapshot is for app {snapshot.AppId}, not {this.AppId} ({this.GameName}). Import cancelled."));
                return false;
            }

            // Built to tolerate a repeated id rather than throw on one. Load already keeps only
            // the first declaration of an id, but a ToDictionary here was one duplicate away
            // from an exception the command running this would have swallowed whole.
            var achievementsById = new Dictionary<string, AchievementViewModel>(StringComparer.Ordinal);
            foreach (var achievement in this._AllAchievements)
            {
                achievementsById.TryAdd(achievement.Id, achievement);
            }

            var statisticsById = new Dictionary<string, StatViewModel>(StringComparer.Ordinal);
            foreach (var statistic in this._AllStatistics)
            {
                statisticsById.TryAdd(statistic.Id, statistic);
            }

            var matchedAchievements = 0;
            foreach (var entry in snapshot.Achievements ?? Enumerable.Empty<AchievementSnapshotEntry>())
            {
                if (string.IsNullOrEmpty(entry?.Id) == true || achievementsById.TryGetValue(entry.Id, out var achievement) == false)
                {
                    continue;
                }

                achievement.TrySetUnlocked(entry.IsAchieved);
                matchedAchievements++;
            }

            var matchedStatistics = 0;
            foreach (var entry in snapshot.Statistics ?? Enumerable.Empty<StatisticSnapshotEntry>())
            {
                if (string.IsNullOrEmpty(entry?.Id) == true || statisticsById.TryGetValue(entry.Id, out var statistic) == false)
                {
                    continue;
                }

                // The live statistic's own type decides how the value is formatted, not
                // whatever a foreign or hand-edited snapshot file might claim -- and in the
                // culture its editor reads, so validation sees the number that was exported.
                statistic.StageImportedValue(entry.Value);
                matchedStatistics++;
            }

            if (matchedAchievements > 0)
            {
                this.AfterAchievementChange();
            }

            this.InfoRaised?.Invoke(matchedAchievements + matchedStatistics == 0
                ? "The snapshot did not match any currently-loaded achievements or statistics."
                : _($"Imported snapshot: staged {matchedAchievements} achievement(s) and {matchedStatistics} statistic(s) for review."));

            return true;
        }

        private async Task ExportSnapshotAsync()
        {
            var suggestedName = _($"{SanitizeFileName(this.GameName)}_{DateTime.Now:yyyyMMdd_HHmmss}.json");

            string path;
            try
            {
                path = await this._DialogService.ShowSaveFileAsync(suggestedName).ConfigureAwait(true);
            }
            catch (Exception e)
            {
                this.ErrorRaised?.Invoke("Failed to open the save dialog:\n" + e.Message);
                return;
            }

            if (string.IsNullOrEmpty(path) == true)
            {
                return;
            }

            try
            {
                var snapshot = this.BuildSnapshot();
                var text = GameSnapshotSerializer.DetectFormat(path) == SnapshotFileFormat.Csv
                    ? GameSnapshotSerializer.ToCsv(snapshot)
                    : GameSnapshotSerializer.ToJson(snapshot);
                await File.WriteAllTextAsync(path, text).ConfigureAwait(true);
                this.InfoRaised?.Invoke(_($"Exported snapshot to {Path.GetFileName(path)}."));
            }
            catch (Exception e)
            {
                this.ErrorRaised?.Invoke("Failed to export snapshot:\n" + e.Message);
            }
        }

        private async Task ImportSnapshotAsync()
        {
            string path;
            try
            {
                path = await this._DialogService.ShowOpenFileAsync().ConfigureAwait(true);
            }
            catch (Exception e)
            {
                this.ErrorRaised?.Invoke("Failed to open the import dialog:\n" + e.Message);
                return;
            }

            if (string.IsNullOrEmpty(path) == true)
            {
                return;
            }

            GameSnapshot snapshot;
            try
            {
                var text = await File.ReadAllTextAsync(path).ConfigureAwait(true);
                snapshot = GameSnapshotSerializer.DetectFormat(path) == SnapshotFileFormat.Csv
                    ? GameSnapshotSerializer.FromCsv(text)
                    : GameSnapshotSerializer.FromJson(text);
            }
            catch (Exception e)
            {
                this.ErrorRaised?.Invoke("Failed to read snapshot file:\n" + e.Message);
                return;
            }

            this.TryApplySnapshot(snapshot);
        }

        /// <summary>Replaces characters a file name cannot contain, for a save dialog's suggested name.</summary>
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name) == true)
            {
                return "snapshot";
            }

            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return builder.ToString();
        }

        /// <summary>
        /// Reproduces the three-step confirmation the tool has always asked for before a reset.
        /// Resetting stats is not reversible.
        /// </summary>
        private async Task ResetAllAsync()
        {
            var confirmed = await this._DialogService.ShowConfirmationAsync(
                "Warning",
                "Are you absolutely sure you want to reset stats?",
                DialogSeverity.Warning).ConfigureAwait(true);
            if (confirmed == false)
            {
                return;
            }

            var includeAchievements = await this._DialogService.ShowConfirmationAsync(
                "Question",
                "Do you want to reset achievements too?",
                DialogSeverity.Question).ConfigureAwait(true);

            var reallySure = await this._DialogService.ShowConfirmationAsync(
                "Warning",
                "Really really sure?",
                DialogSeverity.Error).ConfigureAwait(true);
            if (reallySure == false)
            {
                return;
            }

            if (this._Steam.ResetAllStats(includeAchievements) == false)
            {
                this.ErrorRaised?.Invoke("Failed to reset stats.");
                return;
            }

            this.BeginLoad();
        }

        private void RevertPending()
        {
            foreach (var achievement in this._AllAchievements)
            {
                achievement.RevertPending();
            }

            this.RaiseTotals();
        }

        /// <summary>
        /// Writes the last stored values back over whatever an abandoned store had already set,
        /// so Steam is not left holding changes nothing is going to commit.
        /// </summary>
        /// <remarks>
        /// Setting an achievement or a statistic only changes Steam's local copy; <c>StoreStats</c>
        /// is what commits it, and it commits everything set since the last store -- not just
        /// what the store that calls it happened to set. A batch abandoned part-way through used
        /// to leave its earlier items staged inside Steam while this screen showed them as
        /// reverted, and the next store that succeeded, of anything at all, quietly committed
        /// them along with it. Best-effort by nature: a write refused here has nowhere better to
        /// be reported than the error the caller is already raising.
        /// </remarks>
        private void RollBackStaged(IEnumerable<AchievementViewModel> achievements, IEnumerable<StatViewModel> statistics)
        {
            foreach (var achievement in achievements)
            {
                this._Steam.SetAchievement(achievement.Id, achievement.IsAchieved);
            }

            foreach (var statistic in statistics)
            {
                statistic.RestoreStored(this._Steam);
            }
        }

        private void OnAchievementChanged(AchievementViewModel achievement)
        {
            this.AfterAchievementChange();
        }

        private void OnStatisticChanged(StatViewModel statistic)
        {
            this.Raise(
                nameof(this.ModifiedStatisticCount),
                nameof(this.ModifiedCount),
                nameof(this.IsModified),
                nameof(this.HasValidationErrors));
            this.StoreCommand.RaiseCanExecuteChanged();
            this.QueuedStoreCommand.RaiseCanExecuteChanged();
        }

        private void OnProtectedChangeRejected(AchievementViewModel achievement)
        {
            this.ProtectedChangeRejected?.Invoke(achievement);
        }

        private void AfterAchievementChange()
        {
            this.RaiseTotals();

            // A filtered view of locked or unlocked achievements has to drop entries the user
            // just toggled out of it.
            if (this._Filter != AchievementFilter.All)
            {
                this.ApplyFilter();
            }
        }

        private void RaiseTotals()
        {
            this.Raise(
                nameof(this.UnlockedCount),
                nameof(this.AchievementCount),
                nameof(this.StatisticCount),
                nameof(this.CompletionPercentage),
                nameof(this.CompletionText),
                nameof(this.ModifiedAchievementCount),
                nameof(this.ModifiedStatisticCount),
                nameof(this.ModifiedCount),
                nameof(this.IsModified),
                nameof(this.HasValidationErrors));
            this.StoreCommand.RaiseCanExecuteChanged();
            this.QueuedStoreCommand.RaiseCanExecuteChanged();
        }

        private void RaiseCommandStates()
        {
            this.ReloadCommand.RaiseCanExecuteChanged();
            this.StoreCommand.RaiseCanExecuteChanged();
            this.UnlockAllCommand.RaiseCanExecuteChanged();
            this.LockAllCommand.RaiseCanExecuteChanged();
            this.InvertAllCommand.RaiseCanExecuteChanged();
            this.ResetAllCommand.RaiseCanExecuteChanged();
            this.QueuedStoreCommand.RaiseCanExecuteChanged();
            this.ExportSnapshotCommand.RaiseCanExecuteChanged();
            this.ImportSnapshotCommand.RaiseCanExecuteChanged();
        }

        private bool CanExportSnapshot() => this.IsBusy == false && (this._AllAchievements.Count > 0 || this._AllStatistics.Count > 0);

        private static string TranslateError(int id) => id switch
        {
            2 => "generic error -- this usually means you don't own the game",
            _ => _($"{id}"),
        };
    }
}
