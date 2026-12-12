using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SAM.Core.Settings;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using SAM.UI.Controls;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The picker's ways to hide a game and get it back, as the user reaches them: the card menu, the
    /// Delete key, the banner's Undo, the status bar's Hidden games button and its dialog. Also the
    /// loading overlay, which must give way to the games already found instead of covering them.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class PickerHiddenGamesUiTests
    {
        private static readonly MethodInfo _OnGameListKeyDown = typeof(SAM.Picker.MainWindow)
            .GetMethod("OnGameListKeyDown", BindingFlags.NonPublic | BindingFlags.Instance);

        private readonly WpfTestFixture _Fixture;

        public PickerHiddenGamesUiTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static FakeLibrary SteamOwningThreeGames()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Alpha");
            steam.Add(20, "Beta");
            steam.Add(30, "Gamma");
            return steam;
        }

        private static Task<List<GameListEntry>> ThreeGames(CancellationToken token) =>
            Task.FromResult(new List<GameListEntry> { new(10, "normal"), new(20, "normal"), new(30, "normal") });

        private static SAM.Picker.MainWindow Open(GameLibraryViewModel library)
        {
            var window = new SAM.Picker.MainWindow(library)
            {
                ShowInTaskbar = false,
                Left = -32000,
                Top = -32000,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            window.Show();
            PumpUntil(() => library.IsLoading == false);
            return window;
        }

        private static void Close(Window window)
        {
            window.Close();
            WpfTestFixture.Pump();
        }

        /// <summary>Pumps until <paramref name="done"/> holds, for work finished on another thread.</summary>
        private static bool PumpUntil(Func<bool> done)
        {
            var deadline = Environment.TickCount64 + 10_000;
            WpfTestFixture.Pump();
            while (done() == false)
            {
                if (Environment.TickCount64 > deadline)
                {
                    return false;
                }

                Thread.Sleep(5);
                WpfTestFixture.Pump();
            }

            return true;
        }

        private static ListBox GameList(Window window) => (ListBox)window.FindName("_GameList");

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                {
                    yield return match;
                }

                foreach (var nested in Descendants<T>(child))
                {
                    yield return nested;
                }
            }
        }

        private static string BindingPath(DependencyObject element, DependencyProperty property) =>
            BindingOperations.GetBinding(element, property)?.Path?.Path;

        private static KeyEventArgs Key(Window window, Key key) =>
            new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key) { RoutedEvent = Keyboard.KeyDownEvent };

        [Fact]
        public void TheCardMenuHidesTheGameAndTheBannerOffersToUndoIt()
        {
            this._Fixture.Invoke(() =>
            {
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames);
                var window = Open(library);
                try
                {
                    var list = GameList(window);
                    library.SelectedGame = library.Games.Single(g => g.Id == 20);

                    var menu = list.ContextMenu;
                    menu.PlacementTarget = list;
                    menu.IsOpen = true;
                    WpfTestFixture.Pump();

                    Assert.Same(library, menu.DataContext);
                    var items = menu.Items.OfType<MenuItem>().ToList();
                    Assert.Equal(
                        new[] { "Manage achievements", "Hide from Picker", "Hidden games" },
                        items.Select(AutomationProperties.GetName));
                    Assert.Same(library.LaunchCommand, items[0].Command);
                    Assert.Same(library.HideGameCommand, items[1].Command);

                    Assert.True(items[1].Command.CanExecute(items[1].CommandParameter));
                    items[1].Command.Execute(items[1].CommandParameter);
                    menu.IsOpen = false;
                    WpfTestFixture.Pump();

                    Assert.Equal(new[] { 10u, 30u }, library.Games.Select(g => g.Id));

                    var banner = Descendants<NotificationBanner>(window).Single();
                    Assert.True(banner.IsOpen);
                    Assert.Equal(NotificationSeverity.Success, banner.Severity);
                    Assert.Equal(
                        "Beta is hidden from the Picker. Nothing in Steam changed; Hidden games shows it again.",
                        banner.Message);
                    Assert.Equal("Undo", banner.ActionText);
                    Assert.NotNull(banner.ActionIcon);

                    var undo = Descendants<Button>(banner).Single(b => AutomationProperties.GetName(b) == "Undo");
                    Assert.Equal(Visibility.Visible, undo.Visibility);
                    banner.RetryCommand.Execute(null);
                    WpfTestFixture.Pump();

                    Assert.Equal(new[] { 10u, 20u, 30u }, library.Games.Select(g => g.Id));
                    Assert.Equal(20u, library.SelectedGame.Id);
                }
                finally
                {
                    Close(window);
                }
            });
        }

        /// <summary>
        /// The menu acts on the card under the pointer. Over empty space there is none, and acting on
        /// whatever was selected before would hide a game the user did not point at.
        /// </summary>
        [Fact]
        public void TheCardMenuOpensOverACardButNotOverEmptySpace()
        {
            this._Fixture.Invoke(() =>
            {
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames);
                var window = Open(library);
                try
                {
                    var list = GameList(window);
                    var card = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                    Assert.NotNull(card);

                    Assert.False(RaiseContextMenuOpening(Descendants<TextBlock>(card).First()));
                    Assert.True(RaiseContextMenuOpening(list));
                }
                finally
                {
                    Close(window);
                }
            });
        }

        /// <summary>Raises the menu's opening on <paramref name="element"/>; true when the list refused it.</summary>
        private static bool RaiseContextMenuOpening(UIElement element)
        {
            var constructor = typeof(ContextMenuEventArgs).GetConstructor(
                BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(object), typeof(bool) },
                null);
            var args = (ContextMenuEventArgs)constructor.Invoke(new object[] { element, true });
            args.RoutedEvent = ContextMenuService.ContextMenuOpeningEvent;
            element.RaiseEvent(args);
            return args.Handled;
        }

        [Fact]
        public void DeleteHidesTheSelectedGameAndTheNextOneTakesItsPlace()
        {
            this._Fixture.Invoke(() =>
            {
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames);
                var window = Open(library);
                try
                {
                    var list = GameList(window);
                    library.SelectedGame = library.Games.Single(g => g.Id == 10);

                    var delete = Key(window, System.Windows.Input.Key.Delete);
                    _OnGameListKeyDown.Invoke(window, new object[] { list, delete });
                    WpfTestFixture.Pump();

                    Assert.True(delete.Handled);
                    Assert.Equal(new[] { 20u, 30u }, library.Games.Select(g => g.Id));
                    Assert.Equal(20u, library.SelectedGame.Id);

                    // With nothing selected, Delete hides nothing and is left for others to handle.
                    library.SelectedGame = null;
                    var nothing = Key(window, System.Windows.Input.Key.Delete);
                    _OnGameListKeyDown.Invoke(window, new object[] { list, nothing });
                    Assert.False(nothing.Handled);
                    Assert.Equal(2, library.DisplayedCount);
                }
                finally
                {
                    Close(window);
                }
            });
        }

        [Fact]
        public void TheHiddenGamesButtonAppearsOnceAGameIsHiddenAndSaysHowMany()
        {
            this._Fixture.Invoke(() =>
            {
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames);
                var window = Open(library);
                try
                {
                    var button = Descendants<Button>(window).Single(b => BindingPath(b, AutomationProperties.NameProperty) == nameof(GameLibraryViewModel.HiddenGamesLabel));
                    Assert.NotEqual(Visibility.Visible, button.Visibility);

                    library.HideGame(library.Games[0]);
                    library.HideGame(library.Games[0]);
                    WpfTestFixture.Pump();

                    Assert.Equal(Visibility.Visible, button.Visibility);
                    Assert.Equal("Hidden games (2)", AutomationProperties.GetName(button));
                    Assert.False(string.IsNullOrEmpty(button.ToolTip as string));
                }
                finally
                {
                    Close(window);
                }
            });
        }

        /// <summary>
        /// The overlay used to cover the list for the whole check. Now it shows only while nothing can
        /// be shown, and the games found last time appear under the status bar's progress.
        /// </summary>
        [Fact]
        public void TheLoadingOverlayGivesWayToTheGamesAlreadyFound()
        {
            this._Fixture.Invoke(() =>
            {
                FakeOwnedGameStore store = new();
                store.Lists[FakeSteamAccount.DefaultSteamId] = new List<GameListEntry> { new(10, "normal"), new(20, "normal") };
                TaskCompletionSource<List<GameListEntry>> catalogue = new(TaskCreationOptions.RunContinuationsAsynchronously);
                GameLibraryViewModel library = new(SteamOwningThreeGames(), _ => catalogue.Task, store, null);

                var window = new SAM.Picker.MainWindow(library)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                try
                {
                    Assert.True(PumpUntil(() => library.Games.Count == 2));
                    var overlay = Descendants<StackPanel>(window)
                        .Single(p => BindingPath(p, UIElement.VisibilityProperty) == nameof(GameLibraryViewModel.IsWaitingForGames));

                    Assert.True(library.IsLoading);
                    Assert.NotEqual(Visibility.Visible, overlay.Visibility);
                    Assert.Equal(2, GameList(window).Items.Count);

                    catalogue.SetResult(new List<GameListEntry> { new(10, "normal"), new(20, "normal"), new(30, "normal") });
                    Assert.True(PumpUntil(() => library.IsLoading == false));
                    Assert.Equal(3, GameList(window).Items.Count);
                }
                finally
                {
                    Close(window);
                }
            });
        }

        [Fact]
        public void WithNoGamesFoundBeforeTheOverlayShowsUntilTheListArrives()
        {
            this._Fixture.Invoke(() =>
            {
                TaskCompletionSource<List<GameListEntry>> catalogue = new(TaskCreationOptions.RunContinuationsAsynchronously);
                GameLibraryViewModel library = new(SteamOwningThreeGames(), _ => catalogue.Task, new FakeOwnedGameStore(), null);

                var window = new SAM.Picker.MainWindow(library)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                try
                {
                    WpfTestFixture.Pump();
                    var overlay = Descendants<StackPanel>(window)
                        .Single(p => BindingPath(p, UIElement.VisibilityProperty) == nameof(GameLibraryViewModel.IsWaitingForGames));
                    Assert.Equal(Visibility.Visible, overlay.Visibility);

                    catalogue.SetResult(new List<GameListEntry> { new(10, "normal") });
                    Assert.True(PumpUntil(() => library.IsLoading == false));
                    Assert.NotEqual(Visibility.Visible, overlay.Visibility);
                }
                finally
                {
                    Close(window);
                }
            });
        }

        /// <summary>
        /// Opens the Hidden games dialog with the status bar's button, as a click does, and unhides
        /// <paramref name="appId"/> in it before it closes. The dialog is modal, so that is queued to run
        /// inside its own message loop; the click returns once the dialog has closed.
        /// </summary>
        private static Button UnhideThroughTheStatusBarButton(Window window, uint appId)
        {
            var button = Descendants<Button>(window).Single(b => BindingPath(b, AutomationProperties.NameProperty) == nameof(GameLibraryViewModel.HiddenGamesLabel));
            FocusManager.SetFocusedElement(window, button);
            window.Dispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() =>
                {
                    var dialog = window.OwnedWindows.OfType<SAM.Picker.HiddenGamesWindow>().Single();
                    try
                    {
                        var model = (HiddenGamesViewModel)dialog.DataContext;
                        model.RestoreCommand.Execute(model.Games.Single(g => g.AppId == appId));
                    }
                    finally
                    {
                        dialog.Close();
                    }
                }));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WpfTestFixture.Pump();
            return button;
        }

        /// <summary>
        /// Focus goes back to whatever had it before the dialog, here the status bar's button. Unhiding
        /// the last game takes that button away, and focus went with it: Delete, Enter and the arrow
        /// keys did nothing until the list was clicked (seen on screen before 9.1.0 shipped).
        /// </summary>
        [Fact]
        public void UnhidingTheLastGameInTheDialogLeavesFocusOnTheSelectedGame()
        {
            this._Fixture.Invoke(() =>
            {
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames);
                var window = Open(library);
                try
                {
                    library.HideGame(library.Games.Single(g => g.Id == 10));
                    WpfTestFixture.Pump();

                    var button = UnhideThroughTheStatusBarButton(window, 10);

                    Assert.False(button.IsVisible);
                    Assert.Equal(3, library.DisplayedCount);
                    var card = GameList(window).ItemContainerGenerator.ContainerFromItem(library.SelectedGame);
                    Assert.IsType<ListBoxItem>(card);
                    Assert.Same(card, FocusManager.GetFocusedElement(window));
                }
                finally
                {
                    Close(window);
                }
            });
        }

        /// <summary>With games still hidden the button stays, and keeps the focus it had.</summary>
        [Fact]
        public void WhileGamesStayHiddenFocusGoesBackToTheHiddenGamesButton()
        {
            this._Fixture.Invoke(() =>
            {
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames);
                var window = Open(library);
                try
                {
                    library.HideGame(library.Games.Single(g => g.Id == 10));
                    library.HideGame(library.Games.Single(g => g.Id == 30));
                    WpfTestFixture.Pump();

                    var button = UnhideThroughTheStatusBarButton(window, 10);

                    Assert.True(button.IsVisible);
                    Assert.Equal("Hidden games (1)", AutomationProperties.GetName(button));
                    Assert.Same(button, FocusManager.GetFocusedElement(window));
                }
                finally
                {
                    Close(window);
                }
            });
        }

        [Fact]
        public void TheHiddenGamesDialogNamesEachGameAndShowsThemAgain()
        {
            this._Fixture.Invoke(() =>
            {
                HiddenGameList hidden = new();
                hidden.Hide(10);
                hidden.Hide(30);
                GameLibraryViewModel library = new(SteamOwningThreeGames(), ThreeGames, null, hidden);
                _ = library.LoadAsync();
                Assert.True(PumpUntil(() => library.IsLoading == false));
                HiddenGamesViewModel model = new(library);

                var dialog = new SAM.Picker.HiddenGamesWindow(model)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                dialog.Show();
                try
                {
                    WpfTestFixture.Pump();
                    var unhide = Descendants<Button>(dialog)
                        .Where(b => AutomationProperties.GetName(b)?.StartsWith("Unhide ", StringComparison.Ordinal) == true && b.Command == model.RestoreCommand)
                        .ToList();
                    Assert.Equal(new[] { "Unhide Alpha", "Unhide Gamma" }, unhide.Select(AutomationProperties.GetName));
                    Assert.Equal("2 games are hidden from the Picker. Hiding a game changes nothing in Steam.", model.Summary);

                    unhide[0].Command.Execute(unhide[0].CommandParameter);
                    WpfTestFixture.Pump();

                    Assert.Equal(new[] { "Gamma" }, model.Games.Select(g => g.Name));
                    Assert.Equal(new[] { 10u, 20u }, library.Games.Select(g => g.Id));

                    model.RestoreAllCommand.Execute(null);
                    WpfTestFixture.Pump();

                    Assert.True(model.IsEmpty);
                    Assert.Equal(3, library.DisplayedCount);
                    var empty = Descendants<TextBlock>(dialog).Single(t => t.Text == "No hidden games");
                    Assert.True(empty.IsVisible);
                }
                finally
                {
                    Close(dialog);
                }
            });
        }
    }
}
