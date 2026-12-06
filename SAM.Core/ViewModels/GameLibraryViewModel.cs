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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Steam;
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
            : this(steam, GameCatalog.LoadAsync)
        {
        }

        /// <summary>
        /// Overload that accepts a catalogue source, so the library can be exercised without
        /// a network or a running Steam client.
        /// </summary>
        public GameLibraryViewModel(
            ISteamLibraryService steam,
            Func<CancellationToken, Task<List<GameListEntry>>> catalogLoader)
        {
            this._Steam = steam ?? throw new ArgumentNullException(nameof(steam));
            this._CatalogLoader = catalogLoader ?? throw new ArgumentNullException(nameof(catalogLoader));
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

        /// <summary>Raised when the user activates a game and the shell should open it.</summary>
        public event Action<GameViewModel> LaunchRequested;

        /// <summary>Raised with a message the shell should show as an error.</summary>
        public event Action<string> ErrorRaised;

        public int TotalCount => this._AllGames.Count;

        public int DisplayedCount => this.Games.Count;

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
                var hiddenByCategory = this._AllGames.Values.Count(g => g.Matches(search) == true && this.IsWanted(g) == false);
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
                    this.RefreshCommand.RaiseCanExecuteChanged();
                    this.AddGameCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>
        /// Downloads the catalogue and checks ownership of every entry against Steam.
        /// </summary>
        public async Task LoadAsync()
        {
            if (this._IsLoading == true)
            {
                return;
            }

            this.IsLoading = true;
            try
            {
                this._AllGames.Clear();
                this.Games.Clear();
                this.Raise(nameof(this.TotalCount), nameof(this.DisplayedCount));

                this.Status = "Downloading game list\u2026";

                List<GameListEntry> entries;
                try
                {
                    entries = await this._CatalogLoader(this._ShutdownToken).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception e)
                {
                    this.AddSpacewar();
                    this.ApplyFilter();
                    this.Status = "Could not retrieve the game list.";
                    this.ErrorRaised?.Invoke("Failed to retrieve the game list.\n\n" + e.Message);
                    return;
                }

                if (this._ShutdownToken.IsCancellationRequested == true)
                {
                    return;
                }

                await this.ScanOwnershipAsync(entries).ConfigureAwait(true);
                if (this._ShutdownToken.IsCancellationRequested == true)
                {
                    return;
                }

                this.ApplyFilter();
                this.UpdateIdleStatus();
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

        private async Task ScanOwnershipAsync(List<GameListEntry> entries)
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
                    this.Status = _($"Checking game ownership\u2026 ({i + 1:N0} of {entries.Count:N0})");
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
                    return;
                }

                slice.Restart();
            }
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

        private void ApplyFilter()
        {
            var search = this._SearchText;

            IEnumerable<GameViewModel> matched = this._AllGames.Values
                .Where(g => this.IsWanted(g) && g.Matches(search));

            matched = this._SortOrder switch
            {
                GameSortOrder.NameDescending => matched.OrderByDescending(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
                GameSortOrder.AppId => matched.OrderBy(g => g.Id),
                _ => matched.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
            };

            var previous = this._SelectedGame;

            this.Games.ReplaceAll(matched);

            // Keep the selection if it survived the filter, otherwise fall to the top.
            this.SelectedGame = previous != null && this.Games.Contains(previous) == true
                ? previous
                : this.Games.FirstOrDefault();

            this.Raise(
                nameof(this.TotalCount),
                nameof(this.DisplayedCount),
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
            this.Status = total == 0
                ? "No games found."
                : _($"Showing {this.Games.Count:N0} of {total:N0} {(total == 1 ? "game" : "games")}.");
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
