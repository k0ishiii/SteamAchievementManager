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
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Settings;
using SAM.Core.Steam;
using SAM.Core.Threading;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.ViewModels
{
    public enum GameSortOrder
    {
        NameAscending,
        NameDescending,
        AppId,
    }

    /// <summary>
    /// The picker's screen: loads the catalogue, works out what the user owns, and exposes a
    /// filtered, sorted view of it.
    /// </summary>
    /// <remarks>
    /// Everything here runs on the thread that constructed it, which is also the thread that
    /// owns the Steam pipe. Long operations yield the message loop instead of moving to a
    /// worker, because the Steam calls cannot leave this thread.
    /// <para>
    /// Asking Steam about each of the catalogue's ~100,000 entries takes about two seconds, and the
    /// list used to stay empty until it was done. The games found by the last complete check are
    /// now kept (<see cref="IOwnedGameStore"/>); a load asks Steam about those first, shows the ones
    /// still owned, and then checks the rest of the catalogue for games bought since, adding any it
    /// finds. Nothing is shown that Steam has not just confirmed as owned.
    /// </para>
    /// </remarks>
    public sealed class GameLibraryViewModel : ObservableObject
    {
        private const int _OwnershipSliceMilliseconds = 8;

        /// <summary>
        /// How often the status line counts the ownership scan on. Every change to it is a layout
        /// and a repaint; changed on every slice, for a count moving faster than anyone reads it,
        /// they took about a twelfth of the scan. The slices stay short.
        /// </summary>
        private const int _OwnershipProgressMilliseconds = 100;

        private readonly ISteamLibraryService _Steam;
        private readonly Func<CancellationToken, Task<List<GameListEntry>>> _CatalogLoader;
        private readonly IOwnedGameStore _OwnedGames;
        private readonly HiddenGameList _HiddenGames;
        private readonly Dictionary<uint, GameViewModel> _AllGames;
        private readonly CancellationTokenSource _Shutdown;
        private readonly CancellationToken _ShutdownToken;

        private string _SearchText = "";
        private GameSortOrder _SortOrder = GameSortOrder.NameAscending;
        private bool _ShowNormalGames = true;
        private bool _ShowDemos;
        private bool _ShowMods;
        private bool _ShowJunk;

        private GameViewModel _SelectedGame;
        private string _Status = "Ready.";
        private bool _IsLoading;
        private bool _IsSteamConnected = true;

        /// <summary>
        /// How soon after a game was opened a second request to open the same game is taken as
        /// the first one repeated. Settable internally only, per instance, for tests.
        /// </summary>
        private TimeSpan _RelaunchCooldown = TimeSpan.FromSeconds(3);

        /// <summary>The last save of the hidden games, which the window waits for when it closes.</summary>
        private Task<bool> _PendingHiddenSave;
        private uint _LastLaunchedAppId;
        private long _LastLaunchTick;

        internal TimeSpan RelaunchCooldownForTesting
        {
            set => this._RelaunchCooldown = value;
        }

        /// <summary>
        /// How the ownership scan hands the thread back between slices. The default,
        /// <see cref="Task.Yield"/>, posts the rest of the scan through the current
        /// synchronization context -- which a WPF dispatcher runs at Normal priority, above
        /// rendering and input, so the window did not repaint or answer until the scan was done.
        /// A shell sets this to a yield that ranks below both. Kept as a delegate so this assembly
        /// stays free of any presentation framework.
        /// </summary>
        public Func<Task> YieldBetweenSlices { get; set; } = YieldToContext;

        private static async Task YieldToContext() => await Task.Yield();

        internal const string _DisconnectedMessage =
            "Steam is no longer running. Please launch Steam and restart the application.";

        internal const string _AccountChangedMessage =
            "Steam is now signed in to a different Steam account. Restart the application to list that account's games.";

        /// <summary>Why Steam can no longer be used: it stopped answering, or it answers for another account.</summary>
        private string _OfflineMessage = _DisconnectedMessage;

        public GameLibraryViewModel(ISteamLibraryService steam)
            : this(steam, GameCatalog.LoadAsync, new OwnedGameCache(), HiddenGameList.Load())
        {
        }

        /// <summary>
        /// Overload that accepts a catalogue source, so the library can be exercised without
        /// a network or a running Steam client. It keeps no list of owned games and hides games
        /// in memory only.
        /// </summary>
        public GameLibraryViewModel(
            ISteamLibraryService steam,
            Func<CancellationToken, Task<List<GameListEntry>>> catalogLoader)
            : this(steam, catalogLoader, null, null)
        {
        }

        /// <param name="steam">The Steam client.</param>
        /// <param name="catalogLoader">Where the catalogue of every app comes from.</param>
        /// <param name="ownedGames">
        /// Where the games found by the last complete check are kept, or <see langword="null"/> to
        /// check the whole catalogue before showing anything.
        /// </param>
        /// <param name="hiddenGames">The games the user hid, or <see langword="null"/> for a list kept in memory only.</param>
        public GameLibraryViewModel(
            ISteamLibraryService steam,
            Func<CancellationToken, Task<List<GameListEntry>>> catalogLoader,
            IOwnedGameStore ownedGames,
            HiddenGameList hiddenGames)
        {
            this._Steam = steam ?? throw new ArgumentNullException(nameof(steam));
            this._CatalogLoader = catalogLoader ?? throw new ArgumentNullException(nameof(catalogLoader));
            this._OwnedGames = ownedGames;
            this._HiddenGames = hiddenGames ?? new HiddenGameList();
            this._AllGames = new();
            this._Shutdown = new();
            this._ShutdownToken = this._Shutdown.Token;

            this.Games = new();

            this._IsSteamConnected = steam.IsConnected;

            this.Account = new(steam);
            this.Account.AccountChanged += this.OnAccountChanged;

            this.RefreshCommand = new(this.LoadAsync, () => this._IsLoading == false && this._IsSteamConnected == true);
            this.AddGameCommand = new(this.AddGameById, _ => this._IsLoading == false && this._IsSteamConnected == true);
            this.LaunchCommand = new(
                this.OnLaunchRequested,
                _ => this._SelectedGame != null && this._IsSteamConnected == true);

            // Hiding is a choice about this list only, so it needs neither Steam nor a finished load.
            this.HideGameCommand = new(
                parameter => this.HideGame(parameter as GameViewModel ?? this._SelectedGame),
                parameter => (parameter as GameViewModel ?? this._SelectedGame) != null);

            this._Steam.AppDataChanged += this.OnAppDataChanged;
            this._Steam.Disconnected += this.OnSteamDisconnected;
        }

        /// <summary>The signed-in Steam account, as the account badge shows it.</summary>
        public SteamAccountViewModel Account { get; }

        /// <summary>The filtered, sorted games the view binds to.</summary>
        public BulkObservableCollection<GameViewModel> Games { get; }

        public AsyncRelayCommand RefreshCommand { get; }

        public RelayCommand AddGameCommand { get; }

        public RelayCommand LaunchCommand { get; }

        /// <summary>Hides the game passed as the parameter, or the selected game, from this list.</summary>
        public RelayCommand HideGameCommand { get; }

        /// <summary>Raised when the user activates a game and the shell should open it.</summary>
        public event Action<GameViewModel> LaunchRequested;

        /// <summary>Raised with a message the shell should show as an error.</summary>
        public event Action<string> ErrorRaised;

        /// <summary>
        /// Raised with a message the shell should show as a warning: something the user asked for
        /// happened, but not all of it will last (a hidden game that could not be saved, say).
        /// </summary>
        public event Action<string> WarningRaised;

        /// <summary>Raised after a game was hidden, so the shell can confirm it and offer to undo it.</summary>
        public event Action<GameViewModel> GameHidden;

        public int TotalCount => this._AllGames.Count;

        public int DisplayedCount => this.Games.Count;

        /// <summary>How many of the games found are hidden from the list.</summary>
        public int HiddenCount => this._AllGames.Keys.Count(this._HiddenGames.Contains);

        /// <summary>
        /// How many games are hidden in all, including any this account does not own: the hidden list
        /// is kept for the computer, not for one account.
        /// </summary>
        public int HiddenListCount => this._HiddenGames.Count;

        /// <summary>Whether any game is hidden, so the way to show hidden games again is on screen.</summary>
        public bool HasHiddenGames => this._HiddenGames.Count > 0;

        /// <summary>The label of the button that opens the Hidden games dialog.</summary>
        public string HiddenGamesLabel => _($"Hidden games ({this._HiddenGames.Count:N0})");

        /// <summary>
        /// Why the stored list of hidden games could not be read, or <see langword="null"/>. The list
        /// then starts empty, and the unreadable file is kept rather than written over.
        /// </summary>
        public string HiddenGamesProblem => this._HiddenGames.LoadProblem;

        /// <summary>
        /// True while a load has nothing to show yet. Once the games found so far are on screen, the
        /// rest of the check carries on in the status bar instead of in front of the list.
        /// </summary>
        public bool IsWaitingForGames => this._IsLoading == true && this.Games.Count == 0;

        /// <summary>
        /// Headline for an empty game list. A library that never arrived and a library the
        /// search excluded look identical on screen, and sending the user to change a search
        /// they never typed helps nobody.
        /// </summary>
        public string EmptyTitle => this._AllGames.Count == 0
            ? "No games found"
            : "Nothing matches";

        /// <summary>What to do about it, naming whichever control would actually bring games back.</summary>
        public string EmptyDetail
        {
            get
            {
                if (this._AllGames.Count == 0)
                {
                    return this._IsSteamConnected == false
                        ? "Steam is not reachable, so the list of games you own could not be read. Start Steam, sign in, and refresh."
                        : "No owned games came back from Steam. Refresh to try again, or add a game by its App ID.";
                }

                // Whether the category filters are the thing standing in the way is a question
                // with a real answer, so it is answered rather than guessed at: count what the
                // search alone would have matched. Most of the categories are off by default,
                // so "you have categories turned off" on its own would be true almost always
                // and useful almost never.
                var search = this._SearchText;
                var hiddenByCategory = this._AllGames.Values.Count(
                    g => g.Matches(search) == true && this.IsWanted(g) == false && this.IsHidden(g) == false);
                var hiddenByUser = this._AllGames.Values.Count(g => g.Matches(search) == true && this.IsHidden(g) == true);
                var hasSearch = string.IsNullOrWhiteSpace(search) == false;

                if (hiddenByCategory == 1)
                {
                    return hasSearch == true
                        ? _($"1 game matches \u201c{search}\u201d, but it is in a category that is turned off. Turn that category on along the top.")
                        : "Your only game is in a category that is turned off. Turn that category on along the top.";
                }

                if (hiddenByCategory > 1)
                {
                    return hasSearch == true
                        ? _($"{hiddenByCategory:N0} games match \u201c{search}\u201d, but each is in a category that is turned off. Turn their categories on along the top.")
                        : _($"Each of your {hiddenByCategory:N0} games is in a category that is turned off. Turn their categories on along the top.");
                }

                // Hidden by the user: no filter along the top brings these back, so the message names
                // the one place that does.
                if (hiddenByUser == 1)
                {
                    return hasSearch == true
                        ? _($"1 game matches \u201c{search}\u201d, but you hid it. Open Hidden games to show it again.")
                        : "You hid your only game. Open Hidden games to show it again.";
                }

                if (hiddenByUser > 1)
                {
                    return hasSearch == true
                        ? _($"{hiddenByUser:N0} games match \u201c{search}\u201d, but you hid them. Open Hidden games to show them again.")
                        : _($"You hid all {hiddenByUser:N0} of your games. Open Hidden games to show them again.");
                }

                if (hasSearch == true)
                {
                    return _($"None of your {this._AllGames.Count:N0} games match \u201c{search}\u201d. Press Esc to clear the search.");
                }

                return "Every game is hidden by the filters along the top.";
            }
        }

        /// <summary>
        /// False once Steam has gone away. Every command that reaches the pipe is gated on
        /// this, so nothing is attempted against a dead connection.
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
                this.RefreshCommand.RaiseCanExecuteChanged();
                this.AddGameCommand.RaiseCanExecuteChanged();
                this.LaunchCommand.RaiseCanExecuteChanged();
            }
        }

        /// <summary>Convenience inverse, so the banner can bind without a converter.</summary>
        public bool IsSteamDisconnected => this._IsSteamConnected == false;

        public string DisconnectedMessage => this._OfflineMessage;

        /// <summary>The SteamID64 of the account Steam was signed in to when the library opened.</summary>
        public ulong ActiveSteamId => this._Steam.ActiveSteamId;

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

        public GameSortOrder SortOrder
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

        public bool ShowNormalGames
        {
            get => this._ShowNormalGames;
            set
            {
                if (this.Set(ref this._ShowNormalGames, value) == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        public bool ShowDemos
        {
            get => this._ShowDemos;
            set
            {
                if (this.Set(ref this._ShowDemos, value) == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        public bool ShowMods
        {
            get => this._ShowMods;
            set
            {
                if (this.Set(ref this._ShowMods, value) == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        public bool ShowJunk
        {
            get => this._ShowJunk;
            set
            {
                if (this.Set(ref this._ShowJunk, value) == true)
                {
                    this.ApplyFilter();
                }
            }
        }

        public GameViewModel SelectedGame
        {
            get => this._SelectedGame;
            set
            {
                if (this.Set(ref this._SelectedGame, value) == true)
                {
                    this.LaunchCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public string Status
        {
            get => this._Status;
            private set => this.Set(ref this._Status, value);
        }

        public bool IsLoading
        {
            get => this._IsLoading;
            private set
            {
                if (this.Set(ref this._IsLoading, value) == true)
                {
                    this.Raise(nameof(this.IsWaitingForGames));
                    this.RefreshCommand.RaiseCanExecuteChanged();
                    this.AddGameCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>
        /// Builds the list: first the games the last complete check found, each once Steam confirms
        /// it is still owned, then every other catalogue entry, adding the games bought since.
        /// </summary>
        public async Task LoadAsync()
        {
            if (this._IsLoading == true)
            {
                return;
            }

            Task saving = null;
            this.IsLoading = true;
            try
            {
                this._AllGames.Clear();
                this.Games.Clear();
                this.Raise(nameof(this.TotalCount), nameof(this.DisplayedCount), nameof(this.HiddenCount), nameof(this.IsWaitingForGames));

                var steamId = this._Steam.ActiveSteamId;

                // Started together and read off this thread; the catalogue is only waited for once the
                // games already known are on screen.
                var catalog = this.StartCatalogLoad();
                var known = await this.LoadKnownGamesAsync(steamId).ConfigureAwait(true);
                if (this._ShutdownToken.IsCancellationRequested == true)
                {
                    return;
                }

                if (known.Count > 0)
                {
                    this.Status = "Checking the games you own\u2026";
                    var verified = await this.ScanOwnershipAsync(known, "Checking the games you own").ConfigureAwait(true);
                    if (this._ShutdownToken.IsCancellationRequested == true)
                    {
                        return;
                    }

                    this.ApplyFilter();
                    if (verified == false)
                    {
                        // Steam went away part way: what it confirmed stays on screen, under its message.
                        this.UpdateIdleStatus();
                        return;
                    }

                    this.Status = "Checking for new games\u2026";
                }
                else
                {
                    this.Status = "Downloading game list\u2026";
                }

                List<GameListEntry> entries;
                try
                {
                    entries = await catalog.ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception e)
                {
                    if (this._AllGames.Count == 0)
                    {
                        this.AddSpacewar();
                        this.ApplyFilter();
                        this.Status = "Could not retrieve the game list.";
                        this.ErrorRaised?.Invoke("Failed to retrieve the game list.\n\n" + e.Message);
                    }
                    else
                    {
                        this.Status = "Could not retrieve the game list, so games bought since the last check may be missing.";
                        this.ErrorRaised?.Invoke(
                            "Failed to retrieve the game list. The games shown are the ones found last time that " +
                            "Steam confirmed you still own; any bought since may be missing.\n\n" + e.Message);
                    }

                    return;
                }

                if (this._ShutdownToken.IsCancellationRequested == true)
                {
                    return;
                }

                var shown = this._AllGames.Count;
                var complete = await this.ScanOwnershipAsync(
                    entries,
                    known.Count > 0 ? "Checking for new games" : "Checking game ownership").ConfigureAwait(true);
                if (this._ShutdownToken.IsCancellationRequested == true)
                {
                    return;
                }

                // Filled again only when the check found something: rebuilding the list would also move
                // whatever the user has scrolled to in the meantime.
                if (this._AllGames.Count != shown || known.Count == 0)
                {
                    this.ApplyFilter();
                }
                else
                {
                    this.Raise(nameof(this.TotalCount), nameof(this.HiddenCount));
                }

                this.UpdateIdleStatus();

                if (complete == true && this._IsSteamConnected == true)
                {
                    saving = this.SaveKnownGamesAsync(steamId);
                }
            }
            catch (Exception e)
            {
                this.Status = "Error while building the game list.";
                this.ErrorRaised?.Invoke("Error while building the game list.\n\n" + e.Message);
            }
            finally
            {
                this.IsLoading = false;
            }

            if (saving != null)
            {
                await saving.ConfigureAwait(true);
            }
        }

        /// <summary>
        /// Starts reading the catalogue. A loader that throws before returning a task fails the
        /// task instead, so both kinds of failure take the same path.
        /// </summary>
        private Task<List<GameListEntry>> StartCatalogLoad()
        {
            try
            {
                return this._CatalogLoader(this._ShutdownToken) ??
                       Task.FromException<List<GameListEntry>>(new InvalidOperationException("No game list was returned."));
            }
            catch (Exception e)
            {
                return Task.FromException<List<GameListEntry>>(e);
            }
        }

        /// <summary>The games the last complete check found for this account; empty when there are none to go by.</summary>
        private async Task<List<GameListEntry>> LoadKnownGamesAsync(ulong steamId)
        {
            if (this._OwnedGames == null || steamId == 0)
            {
                return new();
            }

            try
            {
                return await this._OwnedGames.LoadAsync(steamId, this._ShutdownToken).ConfigureAwait(true) ?? new();
            }
            catch (OperationCanceledException)
            {
                return new();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Only the head start is lost: every game is still found by the full check.
                return new();
            }
        }

        private async Task SaveKnownGamesAsync(ulong steamId)
        {
            if (this._OwnedGames == null || steamId == 0)
            {
                return;
            }

            List<GameListEntry> games = this._AllGames.Values.Select(g => new GameListEntry(g.Id, g.Type)).ToList();
            try
            {
                await this._OwnedGames.SaveAsync(steamId, games, this._ShutdownToken).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Only the next start's head start is lost.
            }
        }

        /// <summary>
        /// Narrows the library to a single app id the user typed in, mirroring the old
        /// "add game" behaviour for apps missing from the catalogue.
        /// </summary>
        public void AddGameById(object parameter)
        {
            // Invariant, like every other app id this application parses: an id is a string of
            // digits, not a number in the user's regional format. Zero is not an app at all.
            var text = (parameter as string)?.Trim();
            if (uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var appId) == false ||
                appId == 0)
            {
                this.ErrorRaised?.Invoke("Please enter a valid game ID.");
                return;
            }

            if (this._HiddenGames.Contains(appId) == true)
            {
                this.ErrorRaised?.Invoke("You hid that game from the Picker. Open Hidden games to show it again.");
                return;
            }

            if (this._Steam.OwnsApp(appId) == false)
            {
                this.ErrorRaised?.Invoke("You don't own that game.");
                return;
            }

            this._AllGames.Clear();
            this.Track(appId, "normal");

            this._ShowNormalGames = true;
            this._SearchText = "";
            this.Raise(nameof(this.ShowNormalGames), nameof(this.SearchText));

            this.ApplyFilter();
            this.UpdateIdleStatus();
        }

        /// <summary>
        /// Hides <paramref name="game"/> from the list, on this computer only: nothing in Steam, the
        /// account or the game changes. The selection moves to the game that takes its place.
        /// </summary>
        public void HideGame(GameViewModel game)
        {
            if (game == null || this._HiddenGames.Hide(game.Id) == false)
            {
                return;
            }

            this.ApplyFilter(this.Games.IndexOf(game));
            this.GameHidden?.Invoke(game);
            this.SaveHiddenGames();
        }

        /// <summary>Shows a hidden game in the list again. False when it was not hidden.</summary>
        public bool RestoreGame(uint appId)
        {
            if (this._HiddenGames.Restore(appId) == false)
            {
                return false;
            }

            this.ApplyFilter();
            this.SaveHiddenGames();
            return true;
        }

        /// <summary>Shows every hidden game again; returns how many there were.</summary>
        public int RestoreAllGames()
        {
            var restored = this._HiddenGames.RestoreAll();
            if (restored > 0)
            {
                this.ApplyFilter();
                this.SaveHiddenGames();
            }

            return restored;
        }

        /// <summary>
        /// Every hidden game, by name, for the dialog that shows them again. A game this account does
        /// not own (hidden under another account, or since refunded) is listed by the name Steam
        /// knows, or by its app id.
        /// </summary>
        public IReadOnlyList<HiddenGameItem> GetHiddenGames()
        {
            return this._HiddenGames.AppIds
                .Select(appId => new HiddenGameItem(appId, this.NameOfHiddenGame(appId)))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.AppId)
                .ToList();
        }

        /// <summary>
        /// Waits, for at most <paramref name="timeout"/>, for the last change to the hidden games to
        /// reach the disk, so closing the window straight after hiding a game does not lose it.
        /// </summary>
        public bool WaitForPendingSaves(TimeSpan timeout)
        {
            var saving = this._PendingHiddenSave;
            if (saving == null || saving.IsCompleted == true)
            {
                return true;
            }

            try
            {
                // The save continues on the thread pool, never on this thread, so waiting here cannot
                // stall it.
                return saving.Wait(timeout);
            }
            catch (AggregateException)
            {
                return true;
            }
        }

        private string NameOfHiddenGame(uint appId)
        {
            if (this._AllGames.TryGetValue(appId, out var game) == true)
            {
                return game.Name;
            }

            return this._IsSteamConnected == true ? this._Steam.GetAppName(appId) : null;
        }

        private bool IsHidden(GameViewModel game) => this._HiddenGames.Contains(game.Id);

        private void SaveHiddenGames()
        {
            var countBefore = this._HiddenGames.Count;
            var saving = this._HiddenGames.SaveAsync(CancellationToken.None);
            this._PendingHiddenSave = saving;
            this.ReportHiddenSaveAsync(saving, countBefore).Forget();
        }

        private async Task ReportHiddenSaveAsync(Task<bool> saving, int countBefore)
        {
            bool saved;
            try
            {
                saved = await saving.ConfigureAwait(true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                saved = false;
            }

            // A stored list that could not be opened at start-up is read again by the save, and the
            // games it held are hidden once more; the list is filtered again to match.
            if (this._HiddenGames.Count != countBefore)
            {
                this.ApplyFilter();
            }

            if (saved == false)
            {
                this.WarningRaised?.Invoke(
                    "Could not save the list of hidden games, so this change lasts only until SAM closes.");
            }
        }

        /// <summary>
        /// Pumps Steam callbacks. The shell drives this on a timer, exactly as the Steam
        /// client expects.
        /// </summary>
        public void RunCallbacks()
        {
            this._Steam.RunCallbacks();
            this.Account.Poll();
        }

        /// <summary>
        /// Called by the shell when opening a game it was asked to open did not work, so that
        /// trying again straight away is not mistaken for the double-click the relaunch
        /// cooldown exists to absorb.
        /// </summary>
        public void ReportLaunchFailed(GameViewModel game)
        {
            if (game != null && game.Id == this._LastLaunchedAppId)
            {
                this._LastLaunchedAppId = 0;
            }
        }

        private void OnSteamDisconnected()
        {
            this.GoOffline(_DisconnectedMessage);
        }

        /// <summary>
        /// The list belongs to the account the library opened with; launching or refreshing from it while
        /// Steam answers for another account would mix the two, so the library stops instead.
        /// </summary>
        private void OnAccountChanged()
        {
            this.GoOffline(_AccountChangedMessage);
        }

        private void GoOffline(string message)
        {
            if (this._OfflineMessage != message)
            {
                this._OfflineMessage = message;
                this.Raise(nameof(this.DisconnectedMessage));
            }

            this.IsSteamConnected = false;
            this.Status = message;
        }

        public void Shutdown()
        {
            this._Steam.AppDataChanged -= this.OnAppDataChanged;
            this._Steam.Disconnected -= this.OnSteamDisconnected;
            this.Account.AccountChanged -= this.OnAccountChanged;
            this.Account.Dispose();

            // Cancel, but do not dispose: loads that are still unwinding keep observing the
            // token, and tearing it down here would only trade cancellation for a fault.
            this._Shutdown.Cancel();
        }

        /// <summary>
        /// Asks Steam about each entry in slices, yielding between them. True when every entry was
        /// asked about; false when the load was cancelled or Steam went away first.
        /// </summary>
        private async Task<bool> ScanOwnershipAsync(List<GameListEntry> entries, string activity)
        {
            var slice = Stopwatch.StartNew();
            Stopwatch progress = new();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                this.Track(entry.Id, entry.Type);

                if (slice.ElapsedMilliseconds < _OwnershipSliceMilliseconds)
                {
                    continue;
                }

                if (progress.IsRunning == false || progress.ElapsedMilliseconds >= _OwnershipProgressMilliseconds)
                {
                    this.Status = _($"{activity}\u2026 ({i + 1:N0} of {entries.Count:N0})");
                    progress.Restart();
                }

                // Hand the message loop back so the window keeps painting and responding -- see
                // YieldBetweenSlices for why the default alone does not achieve that.
                await this.YieldBetweenSlices();

                // The yield is also where the callback pump gets to run and notice that Steam
                // has gone. Carrying on past that point would put the rest of a catalogue that
                // can run to tens of thousands of entries through ownership queries against a
                // pipe that can no longer answer any of them.
                if (this._ShutdownToken.IsCancellationRequested == true || this._IsSteamConnected == false)
                {
                    return false;
                }

                slice.Restart();
            }

            return this._ShutdownToken.IsCancellationRequested == false;
        }

        private void Track(uint appId, string type)
        {
            if (this._AllGames.ContainsKey(appId) == true)
            {
                return;
            }

            if (this._Steam.OwnsApp(appId) == false)
            {
                return;
            }

            GameViewModel game = new(appId, type, this._Steam.GetAppName(appId));
            game.UpdateCapsule(this._Steam.GetCapsuleUrl(appId));
            this._AllGames.Add(appId, game);
        }

        private void AddSpacewar()
        {
            this.Track(480, "normal");
        }

        private void OnAppDataChanged(uint appId)
        {
            if (this._AllGames.TryGetValue(appId, out var game) == false)
            {
                return;
            }

            game.UpdateName(this._Steam.GetAppName(appId));

            // The artwork behind the capsule address may have arrived with this update too.
            game.UpdateCapsule(this._Steam.GetCapsuleUrl(appId));
        }

        private bool IsWanted(GameViewModel game)
        {
            return game.Type switch
            {
                "normal" => this._ShowNormalGames,
                "demo" => this._ShowDemos,
                "mod" => this._ShowMods,
                "junk" => this._ShowJunk,
                _ => true,
            };
        }

        /// <param name="fallbackIndex">
        /// Where to select when the selected game is no longer listed: the game now at that position, or
        /// the last one. The first game when not given.
        /// </param>
        private void ApplyFilter(int fallbackIndex = 0)
        {
            var search = this._SearchText;

            IEnumerable<GameViewModel> matched = this._AllGames.Values
                .Where(g => this.IsWanted(g) && this.IsHidden(g) == false && g.Matches(search));

            matched = this._SortOrder switch
            {
                GameSortOrder.NameDescending => matched.OrderByDescending(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
                GameSortOrder.AppId => matched.OrderBy(g => g.Id),
                _ => matched.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
            };

            var previous = this._SelectedGame;

            this.Games.ReplaceAll(matched);

            // Keep the selection if it survived the filter, otherwise take whatever now stands in its place.
            this.SelectedGame = previous != null && this.Games.Contains(previous) == true
                ? previous
                : this.Games.Count == 0
                    ? null
                    : this.Games[Math.Clamp(fallbackIndex, 0, this.Games.Count - 1)];

            this.Raise(
                nameof(this.TotalCount),
                nameof(this.DisplayedCount),
                nameof(this.HiddenCount),
                nameof(this.HiddenListCount),
                nameof(this.HasHiddenGames),
                nameof(this.HiddenGamesLabel),
                nameof(this.IsWaitingForGames),
                nameof(this.EmptyTitle),
                nameof(this.EmptyDetail));

            if (this._IsLoading == false)
            {
                this.UpdateIdleStatus();
            }
        }

        private void UpdateIdleStatus()
        {
            if (this._IsSteamConnected == false)
            {
                // A lost connection outranks any count; filtering must not overwrite it.
                this.Status = this._OfflineMessage;
                return;
            }

            var total = this._AllGames.Count;
            var hidden = this.HiddenCount;
            this.Status = total == 0
                ? "No games found."
                : hidden == 0
                    ? _($"Showing {this.Games.Count:N0} of {total:N0} {(total == 1 ? "game" : "games")}.")
                    : _($"Showing {this.Games.Count:N0} of {total:N0} {(total == 1 ? "game" : "games")} ({hidden:N0} hidden).");
        }

        private void OnLaunchRequested(object parameter)
        {
            var game = parameter as GameViewModel ?? this._SelectedGame;
            if (game == null)
            {
                return;
            }

            // The game window takes a moment to appear, and a double-click that seems not to
            // have worked gets a second one -- which opened the same game twice, in two windows
            // that each store on their own and disagree the moment either one does.
            var now = Environment.TickCount64;
            if (game.Id == this._LastLaunchedAppId &&
                now - this._LastLaunchTick < (long)this._RelaunchCooldown.TotalMilliseconds)
            {
                return;
            }

            this._LastLaunchedAppId = game.Id;
            this._LastLaunchTick = now;
            this.LaunchRequested?.Invoke(game);
        }
    }
}
