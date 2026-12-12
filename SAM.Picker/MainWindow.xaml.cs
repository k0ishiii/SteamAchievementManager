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
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SAM.Core.Steam;
using SAM.Core.Threading;
using SAM.Core.ViewModels;
using SAM.UI;
using SAM.UI.Controls;
using SAM.UI.Imaging;
using static SAM.Core.InvariantShorthand;

namespace SAM.Picker
{
    public partial class MainWindow : ThemedWindow
    {
        private const long _CapsuleCacheBudgetBytes = 80L * 1024 * 1024;
        private const int _MaximumConcurrentCapsuleLoads = 6;

        private static readonly TimeSpan _CacheRetention = TimeSpan.FromDays(90);
        private static readonly TimeSpan _CallbackInterval = TimeSpan.FromMilliseconds(100);

        /// <summary>How long closing waits for a hidden game to be saved before giving up on it.</summary>
        private static readonly TimeSpan _HiddenGamesSaveWait = TimeSpan.FromSeconds(2);

        private readonly GameLibraryViewModel _Library;
        private readonly DispatcherTimer _CallbackTimer;

        public MainWindow(ISteamLibraryService steam)
            : this(new GameLibraryViewModel(
                steam ?? throw new ArgumentNullException(nameof(steam))))
        {
        }

        public MainWindow(GameLibraryViewModel library)
        {
            if (library == null)
            {
                throw new ArgumentNullException(nameof(library));
            }

            this.Capsules = new("logos", _MaximumConcurrentCapsuleLoads, _CapsuleCacheBudgetBytes);

            this._Library = library;
            this._Library.LaunchRequested += this.OnLaunchRequested;
            this._Library.ErrorRaised += this.OnErrorRaised;
            this._Library.WarningRaised += this.OnWarningRaised;
            this._Library.GameHidden += this.OnGameHidden;

            // Below input and rendering, so the window repaints, answers, and pumps Steam's
            // callbacks between slices of the ownership scan instead of only after it.
            this._Library.YieldBetweenSlices = YieldBelowInput;

            this.InitializeComponent();

            this.DataContext = this._Library;

            // Background is outranked by input, so sustained scrolling of a large library
            // could starve the tick indefinitely -- and with it, the liveness check at the
            // end of RunCallbacks that notices Steam has gone away. Input keeps the pump a
            // peer of input processing instead of subordinate to it.
            this._CallbackTimer = new(DispatcherPriority.Input, this.Dispatcher)
            {
                Interval = _CallbackInterval,
            };
            this._CallbackTimer.Tick += this.OnCallbackTick;
        }

        /// <summary>
        /// Bound by the card template. Exposed on the window rather than the view model so the
        /// view model stays free of anything that decodes an image.
        /// </summary>
        public ImageSourceCache Capsules { get; }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            this.Capsules.SchedulePrune(_CacheRetention);
            this._CallbackTimer.Start();
            this._Library.LoadAsync().Forget();

            if (this._Library.HiddenGamesProblem is string problem)
            {
                this.ShowNotification(problem, NotificationSeverity.Warning, null);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            this._CallbackTimer.Stop();
            this._CallbackTimer.Tick -= this.OnCallbackTick;

            this._Library.LaunchRequested -= this.OnLaunchRequested;
            this._Library.ErrorRaised -= this.OnErrorRaised;
            this._Library.WarningRaised -= this.OnWarningRaised;
            this._Library.GameHidden -= this.OnGameHidden;

            // A game hidden just before closing would otherwise be shown again on the next start.
            this._Library.WaitForPendingSaves(_HiddenGamesSaveWait);
            this._Library.Shutdown();

            this.Capsules.Dispose();

            base.OnClosed(e);
        }

        private void OnCallbackTick(object sender, EventArgs e)
        {
            this._Library.RunCallbacks();
        }

        private static async Task YieldBelowInput()
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
        }

        private void OnLaunchRequested(GameViewModel game)
        {
            if (game == null)
            {
                return;
            }

            if (GameProcessLauncher.TryLaunch(game.Id, out var failure) == false)
            {
                // Nothing sensible to retry here: relaunching the picker's own refresh would
                // not touch whatever kept the game window from starting. What the message can do
                // is say which of the three things went wrong, since each has a different fix.
                this.ShowNotification(DescribeLaunchFailure(failure), NotificationSeverity.Error, null);
                this._Library.ReportLaunchFailed(game);
                return;
            }

            // The game window takes a moment to appear, and until it does nothing here changed,
            // which is what made a launch look like a click that had not registered.
            this.ShowNotification(DescribeLaunch(game), NotificationSeverity.Success, null);
        }

        internal static string DescribeLaunch(GameViewModel game) =>
            "Opening " + game.Name + " in its own window\u2026";

        /// <summary>
        /// Turns a launch failure into something the user can act on. Each case has a different
        /// remedy, so they are worth telling apart; none of them mentions an exception type.
        /// </summary>
        private static string DescribeLaunchFailure(GameLaunchFailure failure) => failure switch
        {
            GameLaunchFailure.NotFound =>
                "Could not find SAM.Game.exe. Extract the whole download and keep its files together, " +
                "then try again.",
            GameLaunchFailure.PermissionDenied =>
                "Windows would not allow SAM.Game.exe to start. It may be blocked by security software, " +
                "or the folder may be read-protected.",
            _ =>
                "SAM.Game.exe could not be started. Check that the .NET 10 Desktop Runtime (x86) is installed.",
        };

        private void OnErrorRaised(string message)
        {
            // Every ErrorRaised from the library today traces back to (re)loading the
            // catalogue or checking ownership, so offering to try that again is a reasonable
            // default even for the rarer validation-style messages, where it is merely a
            // harmless no-op instead of a genuine fix.
            this.ShowNotification(message, NotificationSeverity.Error, this._Library.RefreshCommand);
        }

        private void ShowNotification(string message, NotificationSeverity severity, ICommand retry)
        {
            this._Notification.Show(message, severity, retry);
        }

        private void OnWarningRaised(string message)
        {
            this.ShowNotification(message, NotificationSeverity.Warning, null);
        }

        private void OnGameHidden(GameViewModel game)
        {
            this._Notification.Show(
                DescribeHidden(game),
                NotificationSeverity.Success,
                new RelayCommand(() => this.UndoHide(game)),
                "Undo",
                this.TryFindResource("Icon.Undo") as Geometry);

            // Keyboard users carry on from the card that took its place.
            if (Keyboard.FocusedElement is TextBox == false)
            {
                this.FocusGame(this._Library.SelectedGame);
            }
        }

        internal static string DescribeHidden(GameViewModel game) =>
            game.Name + " is hidden from the Picker. Nothing in Steam changed; Hidden games shows it again.";

        private void UndoHide(GameViewModel game)
        {
            if (this._Library.RestoreGame(game.Id) == true && this._Library.Games.Contains(game) == true)
            {
                this._Library.SelectedGame = game;
                this.FocusGame(game);
            }
        }

        /// <summary>
        /// Scrolls <paramref name="game"/>'s card into view and focuses it once the list has made it;
        /// a list just refilled has no cards until its next layout.
        /// </summary>
        private void FocusGame(GameViewModel game)
        {
            if (game == null || this._Library.Games.Contains(game) == false)
            {
                return;
            }

            this._GameList.ScrollIntoView(game);
            this.Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded,
                new Action(() =>
                {
                    if (this._GameList.ItemContainerGenerator.ContainerFromItem(game) is ListBoxItem card)
                    {
                        card.Focus();
                    }
                }));
        }

        private void OnShowHiddenGamesClick(object sender, RoutedEventArgs e)
        {
            this.ShowHiddenGames();
        }

        /// <summary>Opens the Hidden games dialog over this window and waits for it to close.</summary>
        private void ShowHiddenGames()
        {
            HiddenGamesViewModel hiddenGames = new(this._Library);
            HiddenGamesWindow dialog = new(hiddenGames) { Owner = this };
            hiddenGames.ConfirmRestoreAll = count => MessageBox.Show(
                dialog,
                count == 1
                    ? "Show the hidden game in the Picker again?"
                    : _($"Show all {count:N0} hidden games in the Picker again?"),
                "Hidden games",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes;
            dialog.ShowDialog();

            // Focus goes back to what had it before the dialog, often the status bar's Hidden games
            // button, which goes away with the last hidden game. The selected game takes it instead,
            // so Delete, Enter and the arrow keys carry on working without a click.
            if (FocusManager.GetFocusedElement(this) is UIElement focused && focused.IsVisible == true)
            {
                return;
            }

            FocusManager.SetFocusedElement(this, null);
            this.FocusGame(this._Library.SelectedGame);
        }

        /// <summary>
        /// The card menu acts on the selected game, which a right-click has just made the card under
        /// the pointer. Over empty space there is no card, so no menu: acting on a game picked earlier
        /// would hide or open something the user did not point at.
        /// </summary>
        private void OnGameListContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(this._GameList, e.OriginalSource as DependencyObject) is ListBoxItem == false)
            {
                e.Handled = true;
            }
        }

        private void OnGameActivated(object sender, MouseButtonEventArgs e)
        {
            // Routed through the command, rather than calling OnLaunchRequested directly, so
            // CanExecute stays the one place that decides whether a launch is allowed.
            if (this._GameList.SelectedItem is GameViewModel game &&
                this._Library.LaunchCommand.CanExecute(game) == true)
            {
                this._Library.LaunchCommand.Execute(game);
            }
        }

        private void OnGameListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (this._GameList.SelectedItem is GameViewModel selected &&
                    this._Library.HideGameCommand.CanExecute(selected) == true)
                {
                    e.Handled = true;
                    this._Library.HideGameCommand.Execute(selected);
                }

                return;
            }

            if (e.Key != Key.Enter)
            {
                return;
            }

            if (this._GameList.SelectedItem is GameViewModel game)
            {
                e.Handled = true;

                if (this._Library.LaunchCommand.CanExecute(game) == true)
                {
                    this._Library.LaunchCommand.Execute(game);
                }
            }
        }

        private void OnAddGameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            // Through CanExecute, like the button beside the box and every other command route
            // in this window. Pressing Enter used to execute it unconditionally -- mid-refresh,
            // where it cleared the library out from under the ownership scan still filling it,
            // or after Steam had gone, where it queried a pipe that could no longer answer.
            var text = this._AddGameBox.Text;
            if (this._Library.AddGameCommand.CanExecute(text) == true)
            {
                this._Library.AddGameCommand.Execute(text);
            }

            e.Handled = true;
        }

        /// <summary>
        /// Window-wide shortcuts. Handled on the tunnelling Preview pass so they work no
        /// matter which control currently has focus, rather than only when the element that
        /// would otherwise see the key first happens to be the one that cares about it.
        /// </summary>
        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (this.HandleShortcut(e.Key, Keyboard.Modifiers) == true)
            {
                e.Handled = true;
            }
        }

        /// <summary>
        /// The shortcut logic itself, separated from the event handler so it can be exercised
        /// with an explicit modifier set rather than needing Keyboard.Modifiers' real keyboard
        /// state, which nothing outside an actual keypress can fake.
        /// </summary>
        private bool HandleShortcut(Key key, ModifierKeys modifiers)
        {
            switch (key)
            {
                case Key.F when modifiers == ModifierKeys.Control:
                    this._SearchBox.Focus();
                    this._SearchBox.SelectAll();
                    return true;

                case Key.Escape when string.IsNullOrEmpty(this._Library.SearchText) == false:
                    this._Library.SearchText = "";
                    return true;

                case Key.F5:
                    if (this._Library.RefreshCommand.CanExecute(null) == true)
                    {
                        this._Library.RefreshCommand.Execute(null);
                    }
                    return true;

                case Key.Enter when modifiers == ModifierKeys.Control:
                    if (this._Library.LaunchCommand.CanExecute(null) == true)
                    {
                        this._Library.LaunchCommand.Execute(null);
                    }
                    return true;

                default:
                    return false;
            }
        }
    }
}
