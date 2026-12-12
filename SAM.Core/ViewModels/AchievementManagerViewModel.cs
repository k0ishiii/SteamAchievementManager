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
        private bool _IsStatisticsTabSelected;

        /// <summary>Whether the last request for the stats reached Steam; see <see cref="EnsureLoadStarted"/>.</summary>
        private bool _StatsRequested;

        /// <summary>
        /// Set when <see cref="BeginLoad"/> asked for the global percentages along with the stats, so
        /// the rarity check after the load does not ask a second time.
        /// </summary>
        private bool _GlobalPercentagesRequested;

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
        /// nothing is outstanding. Acceptance hangs off this rather than off the dispatch -- for
        /// an ordinary store and for each item of a queued one alike.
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
        /// whatever happens to be pending next. Serialising stores is what makes that sufficient:
        /// the busy gate keeps a second store from starting while one is unconfirmed, and a
        /// queued run waits for each item's verdict before it sends the next, so at most one
        /// store is ever waiting. The one exception, a store given up on unanswered, is tracked
        /// on its own -- see <see cref="_AbandonedVerdicts"/>. (A queued run used to send without
        /// waiting and count its own verdicts in a second bucket; an item Steam then refused had
        /// already been shown as stored, and the reload that followed the refusal quietly dropped
        /// the user's edit.)
        /// </remarks>
        private int _StoreConfirmationsExpected;

        /// <summary>
        /// When each store given up on unanswered was given up on, oldest first.
        /// </summary>
        /// <remarks>
        /// Its verdict may still come. Steam answers in order, so it would arrive ahead of the
        /// verdict of any store sent since, and taking it for that one would report that store on
        /// the strength of an answer to a different one -- "Stored" for a store Steam then refuses.
        /// So the next verdict is dropped for each entry here. An entry stops counting after
        /// <see cref="_AbandonedVerdictLifetime"/>: an answer that late is not coming, and one that
        /// was lost outright must not go on swallowing every later store's verdict.
        /// </remarks>
        private readonly Queue<long> _AbandonedVerdicts = new();

        private TimeSpan _AbandonedVerdictLifetime = TimeSpan.FromMinutes(2);

        internal TimeSpan AbandonedVerdictLifetimeForTesting
        {
            set => this._AbandonedVerdictLifetime = value;
        }

        /// <summary>
        /// How long a dispatched store may go unanswered before it is given up on as
        /// unconfirmed. Steam normally answers within a second or two; this is for the answer
        /// that never comes, which used to hold the screen busy -- every command disabled -- for
        /// the rest of the session. Settable internally only, per instance, for tests.
        /// </summary>
        private TimeSpan _StoreConfirmationTimeout = TimeSpan.FromSeconds(30);

        internal TimeSpan StoreConfirmationTimeoutForTesting
        {
            set => this._StoreConfirmationTimeout = value;
        }

        /// <summary>
        /// A stats delivery that arrived while a store was waiting for its verdict, held back
        /// until the verdict is in.
        /// </summary>
        /// <remarks>
        /// Read in that window, Steam's local copy already holds the values just sent -- set,
        /// not yet kept -- and a reload took them for the stored values. Nothing then looked
        /// pending; if Steam went on to refuse the store, the reload after the refusal found no
        /// edit to keep and the user's changes were gone, under a message saying they were
        /// still pending.
        /// </remarks>
        private int? _DeferredStatsResult;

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

        internal const string _AccountChangedMessage =
            "Steam is now signed in to a different Steam account than the one this window opened with. " +
            "Nothing more will be written; restart the application to manage the account now signed in.";

        /// <summary>Why the window can no longer reach Steam, once it cannot.</summary>
        private string _OfflineMessage = _DisconnectedMessage;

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

            this.Account = new(steam);
            this.Account.AccountChanged += this.OnAccountChanged;
        }

        /// <summary>The signed-in Steam account, as the account badge shows it.</summary>
        public SteamAccountViewModel Account { get; }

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
        /// Raised with a message the shell should show as a warning: something went through,
        /// but not all of it, and the user has something to do about the rest.
        /// </summary>
        public event Action<string> WarningRaised;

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
        /// Whether the statistics tab is the one on screen, so that the footer's count describes
        /// the list the user is looking at. Both tabs share one search, and on the statistics
        /// tab a count of matching achievements answered a question nobody had asked.
        /// </summary>
        public bool IsStatisticsTabSelected
        {
            get => this._IsStatisticsTabSelected;
            set
            {
                // A load or a store in flight narrates its own progress there, and finishes by
                // putting the count back itself.
                if (this.Set(ref this._IsStatisticsTabSelected, value) == true && this.IsBusy == false)
                {
                    this.UpdateStatus();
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

        /// <summary>Why Steam can no longer be reached, for the banner shown once it cannot.</summary>
        public string DisconnectedMessage => this._OfflineMessage;

        /// <summary>The SteamID64 of the account Steam was signed in to when this window opened.</summary>
        public ulong ActiveSteamId => this._Steam.ActiveSteamId;

        /// <summary>Asks Steam for the current stats. The reply arrives on a callback.</summary>
        public void BeginLoad()
        {
            this.SetBusy(true);
            this.Status = "Retrieving stat information\u2026";

            this._StatsRequested = this._Steam.RequestUserStats();
            if (this._StatsRequested == false)
            {
                this.SetBusy(false);
                this.Status = "Failed to request stats.";
                this.ErrorRaised?.Invoke("Failed to request stats from Steam.");
                return;
            }

            // Steam fetches these from its servers, which takes longer than reading the stats. Asked for
            // now rather than once the list is built, they are usually there by the time it is. Only
            // while some rarity is still missing: a reload of a list that has it all asks for nothing.
            if (this._GlobalPercentagesRequested == false && this.IsMissingRarity() == true)
            {
                this._Steam.RequestGlobalAchievementPercentages();
                this._GlobalPercentagesRequested = true;
            }
        }

        /// <summary>
        /// Starts the first load unless it is already under way. The application asks for the stats
        /// before it builds the window, so Steam answers while the window is being made; a request that
        /// failed then is made again here, now that the window is there to report it.
        /// </summary>
        public void EnsureLoadStarted()
        {
            if (this._StatsRequested == false)
            {
                this.BeginLoad();
            }
        }

        /// <summary>True before the first list arrives, and while any achievement still lacks its rarity.</summary>
        private bool IsMissingRarity() =>
            this._AllAchievements.Count == 0 || this._AllAchievements.Any(a => a.RarityPercentage.HasValue == false);

        public void RunCallbacks()
        {
            this._Steam.RunCallbacks();
            this.Account.Poll();
        }

        private void OnSteamDisconnected()
        {
            this.GoOffline(_DisconnectedMessage);
        }

        /// <summary>
        /// Seen by the account badge's own check, between writes. The check before each write
        /// (<see cref="ConfirmSameAccount"/>) stays: it is the one that guarantees no write reaches
        /// another account.
        /// </summary>
        private void OnAccountChanged()
        {
            this.GoOffline(_AccountChangedMessage);
        }

        /// <summary>
        /// Stops all further writes: the pipe has gone, or it now answers for a different account.
        /// </summary>
        private void GoOffline(string message)
        {
            // A store still waiting on a verdict will never get one now. Abandoning it is what
            // keeps the screen from sitting on "Saving..." for the rest of the session; saying
            // it was not confirmed is the only honest reading, since the values may or may not
            // have reached Steam before the pipe went away.
            var wasAwaitingConfirmation = this.AbandonPendingStore();
            this._AbandonedVerdicts.Clear();
            this._DeferredStatsResult = null;

            if (this._OfflineMessage != message)
            {
                this._OfflineMessage = message;
                this.Raise(nameof(this.DisconnectedMessage));
            }

            this.IsSteamConnected = false;
            this.SetBusy(false);

            // Clearing the pending store above changes the composed busy state, and nothing else
            // here announces that: SetBusy only raises when its own half moves, and by this point
            // Store has already released it. Without this the busy indicator bound to IsBusy
            // would stay on screen for the rest of the session.
            this.RaiseBusyState();

            this.Status = message;

            if (wasAwaitingConfirmation == true)
            {
                this.ErrorRaised?.Invoke(
                    "Steam disconnected before confirming the last store, so it may not have been saved.");
            }

            // And a queued run stops here, rather than going on to send its remaining items into
            // a pipe that can no longer answer for any of them. Last, deliberately: cancelling can
            // resume the run inline, right here, and it has to find the disconnect already
            // recorded -- otherwise it signed off as if it had simply been stopped by the user.
            this._QueuedStoreCancellation?.Cancel();
        }

        /// <summary>
        /// Whether Steam is still signed in to the account this window opened with, asked afresh
        /// before every write. If it is not, the window goes offline instead of writing.
        /// </summary>
        /// <remarks>
        /// Everything on screen -- the account badge, the values, the pending edits -- belongs to
        /// the account read at start-up, and a write sent after a switch would land on another
        /// account. An id that cannot be read (0) is not taken as a switch.
        /// </remarks>
        private bool ConfirmSameAccount()
        {
            var current = this._Steam.CurrentSteamId;
            var opened = this._Steam.ActiveSteamId;
            if (current == 0 || opened == 0 || current == opened)
            {
                return true;
            }

            // Said once, by the offline banner and the status bar; an error notification with the
            // same words under the banner only repeated it.
            this.GoOffline(_AccountChangedMessage);
            return false;
        }

        /// <summary>
        /// What closing right now would leave undone, in words for the close prompt, or
        /// <see langword="null"/> when closing loses nothing.
        /// </summary>
        /// <remarks>
        /// Three different situations used to share one prompt -- "changes that have not been
        /// stored" -- including the two where a store was already on its way, one of which may
        /// well have been saved. Each gets the sentence that is true of it.
        /// </remarks>
        public string DescribeUnsavedWork()
        {
            if (this._IsQueuedStoreRunning == true)
            {
                return "A gradual store is still running. Closing stops it, and the achievements it has not reached yet stay unstored.";
            }

            if (this._PendingStore != null)
            {
                return "Steam has not confirmed your last store yet, so it may not have been saved.";
            }

            return this.IsModified == true
                ? "You have changes that have not been stored to Steam."
                : null;
        }

        public void Shutdown()
        {
            this._Steam.UserStatsReceived -= this.OnUserStatsReceived;
            this._Steam.UserStatsStored -= this.OnUserStatsStored;
            this._Steam.Disconnected -= this.OnSteamDisconnected;
            this.Account.AccountChanged -= this.OnAccountChanged;
            this.Account.Dispose();

            // A store still waiting on Steam's verdict is abandoned rather than completed:
            // nothing on the way out may claim a persistence this view model never had
            // confirmed.
            this.AbandonPendingStore();
            this._AbandonedVerdicts.Clear();
            this._DeferredStatsResult = null;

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
            // Held back while a store waits for its verdict -- see _DeferredStatsResult.
            if (this._PendingStore != null)
            {
                this._DeferredStatsResult = result;
                return;
            }

            this.HandleUserStatsAsync(result).Forget();
        }

        /// <summary>Runs a stats delivery that arrived while a store was waiting, if one did.</summary>
        private void RunDeferredStatsDelivery()
        {
            if (this._DeferredStatsResult.HasValue == false || this._PendingStore != null)
            {
                return;
            }

            var result = this._DeferredStatsResult.Value;
            this._DeferredStatsResult = null;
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

            // The values delivered are those of whichever account Steam is signed in to now. After
            // a switch they are another account's, and loading them would show that account's
            // achievements under this window's account.
            if (this.ConfirmSameAccount() == false)
            {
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

            // A store may have been sent while the schema was being read. Its values are in
            // Steam's local copy but not yet kept, so the lists are not rebuilt from that copy
            // until the verdict is in -- see _DeferredStatsResult.
            if (this._PendingStore != null)
            {
                this._DeferredStatsResult = result;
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

            if (this._GlobalPercentagesRequested == false)
            {
                this._Steam.RequestGlobalAchievementPercentages();
            }

            this._GlobalPercentagesRequested = false;

            try
            {
                // The first look is straight away: asked for with the stats, the percentages have
                // usually arrived by the time the list has.
                for (var attempt = 0; attempt <= maximumAttempts; attempt++)
                {
                    if (attempt > 0)
                    {
                        await Task.Delay(interval, this._ShutdownToken).ConfigureAwait(true);
                    }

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
                this.Status = this._OfflineMessage;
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

            if (this._IsStatisticsTabSelected == true)
            {
                var statistics = this._AllStatistics.Count;
                this.Status = statistics == 0
                    ? "No statistics found."
                    : _($"Showing {this.Statistics.Count:N0} of {statistics:N0} {Noun(statistics, "statistic", "statistics")}.");
                return;
            }

            var achievements = this._AllAchievements.Count;
            this.Status = achievements == 0
                ? "No achievements found."
                : _($"Showing {this.Achievements.Count:N0} of {achievements:N0} {Noun(achievements, "achievement", "achievements")}.");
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

            if (this.ConfirmSameAccount() == false)
            {
                return;
            }

            this.SetBusy(true);
            try
            {
                var achievements = this._AllAchievements.Where(a => a.IsModified).ToList();
                for (var i = 0; i < achievements.Count; i++)
                {
                    var achievement = achievements[i];
                    if (achievement.Store(this._Steam) == true)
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

                var pending = new PendingStore(achievements, statistics, isQueuedItem: false);
                if (this.Dispatch(pending) == false)
                {
                    // Nothing was dispatched, so no verdict is coming for it. This is the one
                    // path that is genuinely settled synchronously -- but everything set above is
                    // still sitting in Steam's local copy, waiting for the next store to commit.
                    this.ErrorRaised?.Invoke("An error occurred while storing, aborting.");
                    this.RollBackStaged(achievements, statistics);
                    this.RevertPending();
                    return;
                }

                // Nothing is accepted here. The values are with Steam, not yet kept by it;
                // OnUserStatsStored is what decides which of those two this turns out to be.
                if (this._PendingStore == pending)
                {
                    this.Status = _($"Saving {DescribeCounts(achievements.Count, statistics.Count)}\u2026");
                }
            }
            finally
            {
                this.SetBusy(false);
            }
        }

        /// <summary>
        /// Sends a store whose values are already set, and starts waiting for Steam's verdict on
        /// it. Returns false, with nothing left pending, when Steam would not take the request.
        /// </summary>
        private bool Dispatch(PendingStore pending)
        {
            // Recorded before the request rather than after it. Steam's verdict can arrive on the
            // very next callback pump, and a confirmation that landed before this view model knew
            // what it was confirming would be dropped as unsolicited.
            this._PendingStore = pending;
            this._StoreConfirmationsExpected++;
            foreach (var achievement in pending.Achievements)
            {
                achievement.MarkStoring();
            }

            this.RaiseBusyState();

            if (this._Steam.StoreStats() == false)
            {
                this._StoreConfirmationsExpected--;
                this._PendingStore = null;
                foreach (var achievement in pending.Achievements)
                {
                    achievement.MarkNotSent();
                }

                this.RaiseBusyState();
                return false;
            }

            // Already settled if the verdict came back inside the call; otherwise watched, so an
            // answer that never comes cannot hold the screen for good.
            if (this._PendingStore == pending)
            {
                this.WatchForVerdictAsync(pending).Forget();
            }

            return true;
        }

        private async Task WatchForVerdictAsync(PendingStore pending)
        {
            try
            {
                await Task.Delay(this._StoreConfirmationTimeout, this._ShutdownToken).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (this._PendingStore != pending)
            {
                // Settled, or already given up on for some other reason. Settling again is a
                // no-op for a store that was answered, and the last word for one whose answer
                // was taken off the books without ever reaching it.
                pending.Settle(null);
                return;
            }

            this.AbandonPendingStore();

            // Its answer may still come, ahead of any later store's -- see _AbandonedVerdicts.
            this._AbandonedVerdicts.Enqueue(Environment.TickCount64);

            // The reload below (or, for a queued item, the one its run asks for) reads Steam
            // afresh. A delivery held back while waiting would only finish ahead of it, and in
            // doing so report the screen idle before the reload has answered.
            this._DeferredStatsResult = null;
            this.RaiseBusyState();

            // A queued run reports from its own completion path, which sees this as an item
            // Steam never answered for.
            if (pending.IsQueuedItem == false)
            {
                this.ReportStoreNotConfirmed(null);
            }
        }

        /// <summary>
        /// Gives up on the store waiting for Steam's verdict, if there is one -- the pipe has
        /// gone, the window is closing, or Steam has not answered in time. Returns whether one
        /// was waiting.
        /// </summary>
        private bool AbandonPendingStore()
        {
            var pending = this._PendingStore;
            this._PendingStore = null;
            this._StoreConfirmationsExpected = 0;
            if (pending != null)
            {
                // Sent and never answered: whether Steam kept it is unknown until Steam is read again.
                foreach (var achievement in pending.Achievements)
                {
                    achievement.MarkUnconfirmed();
                }
            }

            pending?.Settle(null);
            return pending != null;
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
            // The answer to a store already given up on, if one is still due, comes first.
            var now = Environment.TickCount64;
            while (this._AbandonedVerdicts.Count > 0 &&
                   now - this._AbandonedVerdicts.Peek() > (long)this._AbandonedVerdictLifetime.TotalMilliseconds)
            {
                this._AbandonedVerdicts.Dequeue();
            }

            if (this._AbandonedVerdicts.Count > 0)
            {
                this._AbandonedVerdicts.Dequeue();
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

        /// <summary>Steam's verdict on the store waiting for it.</summary>
        private void HandleStoreConfirmation(int result)
        {
            var pending = this._PendingStore;
            this._PendingStore = null;

            if (pending == null)
            {
                this.RaiseBusyState();
                this.RunDeferredStatsDelivery();
                return;
            }

            try
            {
                if (result == _ResultOk)
                {
                    // What each item sent is what is accepted -- an edit made while the verdict was
                    // on its way was not part of this store, and stays pending for the next one.
                    var now = DateTime.Now;
                    foreach (var achievement in pending.Achievements)
                    {
                        achievement.AcceptStored(now);
                    }

                    foreach (var statistic in pending.Statistics)
                    {
                        statistic.AcceptStored();
                    }

                    this.RaiseTotals();
                }
                else
                {
                    // One verdict covers the whole store, so every achievement it carried was refused.
                    foreach (var achievement in pending.Achievements)
                    {
                        achievement.MarkStoreFailed();
                    }
                }

                this.RaiseBusyState();
            }
            finally
            {
                // Settled whatever the notifications above did. A queued run is waiting on this,
                // and a handler that threw -- which the callback pump would swallow -- must not
                // leave it waiting for the rest of the session.
                pending.Settle(result);
            }

            if (pending.IsQueuedItem == true)
            {
                // The run narrates its own progress and reports how it ended. A refusal ends it
                // with a reload of what Steam holds now; a delivery held back while the item
                // waited would only finish ahead of that reload and report the screen idle before
                // it had answered, so it is superseded, as for any other refusal below.
                if (result == _ResultOk)
                {
                    this.RunDeferredStatsDelivery();
                }
                else
                {
                    this._DeferredStatsResult = null;
                }

                return;
            }

            if (result == _ResultOk)
            {
                this.InfoRaised?.Invoke(
                    _($"Stored {DescribeCounts(pending.Achievements.Count, pending.Statistics.Count)}."));
                this.UpdateStatus();
                this.RunDeferredStatsDelivery();
                return;
            }

            // Refused, or answered with something this application cannot interpret. Either way
            // the values were not kept, so nothing is accepted and the edits stay staged --
            // discarding what the user typed would lose work Steam never took. The reload below
            // reads what Steam holds now, so a delivery held back while waiting is superseded.
            this._DeferredStatsResult = null;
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
        private void ReportStoreNotConfirmed(int? result)
        {
            this.ErrorRaised?.Invoke(result == _ResultInvalidParameter
                ? "Steam rejected the store: one or more values broke a limit set by the game, or " +
                  "were out of date. Steam has restored its own values; your changes are still not stored."
                : "Steam did not confirm the store, so the changes may not have been saved. Reloading.");

            this.BeginLoad();
        }

        /// <summary>
        /// What one store -- an ordinary one, or one item of a queued run -- sent and is waiting
        /// on Steam to confirm, held because acceptance happens when the verdict arrives rather
        /// than when the request goes out.
        /// </summary>
        private sealed class PendingStore
        {
            // Continuations run asynchronously: the verdict is settled from inside the Steam
            // callback pump, and a queued run resuming inline there would go on to send its next
            // item from the middle of that dispatch.
            private readonly TaskCompletionSource<int?> _Verdict = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public PendingStore(List<AchievementViewModel> achievements, List<StatViewModel> statistics, bool isQueuedItem)
            {
                this.Achievements = achievements;
                this.Statistics = statistics;
                this.IsQueuedItem = isQueuedItem;
            }

            public List<AchievementViewModel> Achievements { get; }

            public List<StatViewModel> Statistics { get; }

            public bool IsQueuedItem { get; }

            /// <summary>
            /// Steam's result for this store, or <see langword="null"/> once it has been given up
            /// on unanswered.
            /// </summary>
            public Task<int?> Verdict => this._Verdict.Task;

            public void Settle(int? result) => this._Verdict.TrySetResult(result);
        }

        /// <summary>
        /// Stores every pending achievement one at a time instead of in a single batch, so a
        /// large set of changes is never all-or-nothing: each achievement is set, stored, and
        /// confirmed by Steam before the next one starts, and the whole thing can be stopped
        /// partway through without losing whatever already went through.
        /// </summary>
        /// <remarks>
        /// Statistics are not part of this: they store as an ordinary batch alongside the
        /// first achievement, since staging them one at a time has no comparable benefit.
        ///
        /// An item counts as stored only once Steam's verdict on it is in, exactly as an
        /// ordinary store does. The run used to accept each item the moment it was sent and go
        /// on, so an item Steam then refused had already been shown as stored -- and the reload
        /// that followed the refusal found no edit left to keep. Waiting costs the verdict's
        /// round trip per item, which the pause between items already dwarfs.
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

            var total = achievements.Count;
            var stored = 0;
            string failure = null;
            int? refusal = null;
            var unanswered = false;
            try
            {
                var statistics = this._AllStatistics.Where(s => s.IsModified == true).ToList();
                var statisticsSent = false;

                for (var i = 0; i < achievements.Count; i++)
                {
                    if (token.IsCancellationRequested == true ||
                        this._IsSteamConnected == false ||
                        this.ConfirmSameAccount() == false)
                    {
                        break;
                    }

                    // Taken from the list as it stood when the run started, so it is checked
                    // again here: a change the user has since put back is no longer theirs to
                    // send -- sending it anyway was a write nobody asked for -- and one a reload
                    // has since marked protected would only be refused, stopping the run.
                    var achievement = achievements[i];
                    if (achievement.IsModified == false || achievement.IsProtected == true)
                    {
                        total--;
                        this.QueuedStoreTotal = total;
                        continue;
                    }

                    // Named as the list names it: a hidden achievement the user has not revealed
                    // keeps its name hidden here too.
                    this.Status = _($"Storing {stored + 1} of {total}: {achievement.DisplayName}\u2026");

                    if (achievement.Store(this._Steam) == false)
                    {
                        failure = _($"An error occurred while setting the state for {achievement.Id}, stopping the queue.");
                        break;
                    }

                    // The first item sent also carries any pending statistics, so they are not
                    // silently dropped by a queue that only ever iterates achievements.
                    var itemStatistics = new List<StatViewModel>();
                    if (statisticsSent == false)
                    {
                        statisticsSent = true;
                        foreach (var statistic in statistics)
                        {
                            if (statistic.Store(this._Steam) == false)
                            {
                                failure = _($"An error occurred while setting the value for {statistic.Id}, stopping the queue.");
                                break;
                            }

                            itemStatistics.Add(statistic);
                        }
                    }

                    if (failure != null)
                    {
                        // This item's achievement, and whatever statistics went through before
                        // the one that failed, are set but will now never be stored by this run.
                        this.RollBackStaged(new[] { achievement }, itemStatistics);
                        break;
                    }

                    var pending = new PendingStore(new List<AchievementViewModel> { achievement }, itemStatistics, isQueuedItem: true);
                    if (this.Dispatch(pending) == false)
                    {
                        failure = "An error occurred while storing, stopping the queue.";
                        this.RollBackStaged(new[] { achievement }, itemStatistics);
                        break;
                    }

                    // Not cancellable: an item already sent is settled by Steam's answer to it, and
                    // a cancel only keeps the next one from starting. A verdict that is never
                    // coming -- disconnect, shutdown, no answer in time -- settles it as null.
                    var verdict = await pending.Verdict.ConfigureAwait(true);
                    if (verdict.HasValue == false)
                    {
                        unanswered = true;
                        break;
                    }

                    if (verdict.Value != _ResultOk)
                    {
                        // Steam answers per store, so this is the item it refused. It was never
                        // accepted, so it is still pending; nothing after it is sent.
                        refusal = verdict.Value;
                        break;
                    }

                    stored++;
                    this.QueuedStoreCompleted = stored;

                    if (i < achievements.Count - 1)
                    {
                        this.Status = _($"Stored {stored} of {total}. {total - stored} more queued\u2026");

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
            if (this._ShutdownToken.IsCancellationRequested == true || this._IsSteamConnected == false)
            {
                // Nowhere left to report to, or the disconnect has already said its piece --
                // including that the last store may not have been saved.
                return;
            }

            if (refusal.HasValue == true || unanswered == true)
            {
                this.ReportStoreNotConfirmed(refusal);
                return;
            }

            if (failure != null)
            {
                // Said as the error it is. A success message after it used to replace it in the
                // banner -- and then close itself -- so the failure was never seen.
                this.ErrorRaised?.Invoke(failure + " " +
                    _($"Stored {stored} of {total} {Noun(total, "achievement", "achievements")} before it stopped."));
                return;
            }

            this.InfoRaised?.Invoke(stored == total
                ? _($"Stored {stored} of {total} {Noun(total, "achievement", "achievements")}.")
                : _($"Queued store stopped after {stored} of {total} {Noun(total, "achievement", "achievements")}."));
        }

        /// <summary>
        /// "1 achievement", "2 achievements and 1 statistic": each count in the right number,
        /// and a kind with nothing in it left out, unless both are empty.
        /// </summary>
        internal static string DescribeCounts(int achievements, int statistics)
        {
            var achievementPart = _($"{achievements:N0} {Noun(achievements, "achievement", "achievements")}");
            var statisticPart = _($"{statistics:N0} {Noun(statistics, "statistic", "statistics")}");

            if (statistics == 0)
            {
                return achievementPart;
            }

            return achievements == 0
                ? statisticPart
                : achievementPart + " and " + statisticPart;
        }

        private static string Noun(int count, string one, string many) => count == 1 ? one : many;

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
            var withheldStatistics = 0;
            foreach (var entry in snapshot.Statistics ?? Enumerable.Empty<StatisticSnapshotEntry>())
            {
                if (string.IsNullOrEmpty(entry?.Id) == true || statisticsById.TryGetValue(entry.Id, out var statistic) == false)
                {
                    continue;
                }

                // Skipped, as a bulk toggle skips a protected achievement. Staging one used to
                // put a validation error on an editor that cannot be used -- and that error
                // refused every store until a reload happened to clear it.
                if (statistic.IsProtected == true)
                {
                    continue;
                }

                // Editing statistics asks for an explicit acknowledgement that it can break
                // games, and an import is not a way around it: it used to stage values into
                // editors that, with the box unticked, could not even be changed back, and the
                // next store wrote them.
                if (this._AllowStatEditing == false)
                {
                    // Only worth mentioning if importing it would have changed something; an
                    // export carries every statistic, changed or not.
                    if (statistic.WouldChange(entry.Value) == true)
                    {
                        withheldStatistics++;
                    }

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

            // Raised as a warning when something was left out: it asks the user to do something,
            // and a confirmation closes on its own before they may have read it.
            var outcome = DescribeImport(matchedAchievements, matchedStatistics, withheldStatistics);
            if (withheldStatistics > 0)
            {
                this.WarningRaised?.Invoke(outcome);
            }
            else
            {
                this.InfoRaised?.Invoke(outcome);
            }

            return true;
        }

        /// <summary>The largest file an import will read.</summary>
        internal const long MaximumSnapshotFileLength = 16L * 1024 * 1024;

        private const string _StatisticEditingHint =
            "turn on \u201cI understand that editing statistics can break games\u201d on the Statistics tab and import again";

        private static string DescribeImport(int achievements, int statistics, int withheldStatistics)
        {
            if (achievements + statistics == 0)
            {
                return withheldStatistics == 0
                    ? "The snapshot did not match any currently-loaded achievements or statistics."
                    : _($"Nothing was staged: the snapshot only has statistics, and statistic editing is off. To include them, {_StatisticEditingHint}.");
            }

            var staged = _($"Imported snapshot: staged {achievements} achievement(s) and {statistics} statistic(s) for review.");
            return withheldStatistics == 0
                ? staged
                : staged + _($" {withheldStatistics} statistic(s) were left out because statistic editing is off; to include them, {_StatisticEditingHint}.");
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
                // A snapshot is kilobytes even for a game with thousands of achievements. The
                // bound keeps a file picked by mistake -- a video, a disk image -- from being read
                // whole into a 32-bit process before anything notices it is not one.
                if (new FileInfo(path).Length > MaximumSnapshotFileLength)
                {
                    throw new FormatException("The file is far too large to be a snapshot.");
                }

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

            // Each answer above took a modal dialog, and the callback pump keeps running under
            // one: Steam can have gone away, or the window begun closing, while the questions were
            // up. An irreversible reset is not sent on the strength of a check made before them.
            if (this._ShutdownToken.IsCancellationRequested == true)
            {
                return;
            }

            if (this._IsSteamConnected == false)
            {
                this.ErrorRaised?.Invoke("Steam went away before the reset could be sent, so nothing was reset.");
                return;
            }

            if (this.ConfirmSameAccount() == false)
            {
                return;
            }

            if (this._Steam.ResetAllStats(includeAchievements) == false)
            {
                this.ErrorRaised?.Invoke("Failed to reset stats.");
                return;
            }

            // A reset stores on its own, and Steam answers that store like any other. Booked like
            // the answer to a store given up on, so it is dropped rather than taken for the answer
            // to whatever the user stores next.
            this._AbandonedVerdicts.Enqueue(Environment.TickCount64);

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
                achievement.RestoreStored(this._Steam);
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
