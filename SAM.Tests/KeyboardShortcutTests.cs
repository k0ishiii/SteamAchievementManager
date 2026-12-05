using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Exercises the shells' window-wide keyboard shortcuts. HandleShortcut takes the
    /// modifier set as a parameter specifically so these can supply Control explicitly --
    /// Keyboard.Modifiers itself reflects the real OS keyboard state, which nothing outside
    /// an actual keypress can fake.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class KeyboardShortcutTests
    {
        private readonly WpfTestFixture _Fixture;

        public KeyboardShortcutTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static bool InvokeShortcut(object window, Key key, ModifierKeys modifiers)
        {
            var method = window.GetType().GetMethod("HandleShortcut", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(method);
            return (bool)method.Invoke(window, new object[] { key, modifiers });
        }

        private static T FindByName<T>(FrameworkElement root, string name) where T : FrameworkElement
        {
            return root.FindName(name) as T;
        }

        [Fact]
        public void GameShellCtrlFFocusesAndSelectsTheSearchBox()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());
                var searchBox = FindByName<TextBox>(window, "_SearchBox");
                Assert.NotNull(searchBox);

                var handled = InvokeShortcut(window, Key.F, ModifierKeys.Control);
                WpfTestFixture.Pump();

                Assert.True(handled);
                AssertFocusMovedTo(window, searchBox);

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        /// <summary>
        /// The search filters both lists, but the only search box used to live inside the
        /// Achievements tab. A tab that is not selected is not in the visual tree at all, so from
        /// the Statistics tab Ctrl+F aimed at a box that could not take focus and nothing
        /// happened -- and a search typed on the other tab went on hiding statistics with nothing
        /// on screen to say why.
        /// </summary>
        [Fact]
        public void GameShellCtrlFOnTheStatisticsTabFocusesASearchBoxOnThatTab()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());
                FindVisualChildren<TabControl>(window)[0].SelectedIndex = 1;
                WpfTestFixture.Pump();

                Assert.True(InvokeShortcut(window, Key.F, ModifierKeys.Control));
                WpfTestFixture.Pump();

                var focused = FocusManager.GetFocusedElement(window) as TextBox;
                Assert.NotNull(focused);
                Assert.True(focused.IsVisible, "Ctrl+F focused a search box that is not on the tab being shown.");
                Assert.Equal(
                    nameof(AchievementManagerViewModel.SearchText),
                    BindingOperations.GetBinding(focused, TextBox.TextProperty)?.Path.Path);

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void GameShellShowsASearchTypedOnOneTabOnTheOtherTabToo()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());
                manager.SearchText = "kills";

                FindVisualChildren<TabControl>(window)[0].SelectedIndex = 1;
                WpfTestFixture.Pump();

                var visibleSearchBoxes = FindVisualChildren<TextBox>(window).FindAll(box =>
                    box.IsVisible == true &&
                    BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path == nameof(AchievementManagerViewModel.SearchText));
                Assert.Equal("kills", Assert.Single(visibleSearchBoxes).Text);

                manager.SearchText = "";
                window.Close();
                WpfTestFixture.Pump();
            });
        }

        /// <summary>
        /// Checks the window's own focused element -- logical focus, which is what the shortcut
        /// sets -- rather than keyboard focus. Keyboard focus follows logical focus only while
        /// the window is the foreground window, which a test on a shared desktop, or on a CI
        /// runner with no interactive one, cannot count on; asserting it made these tests fail
        /// whenever anything else happened to be in front.
        /// </summary>
        private static void AssertFocusMovedTo(Window window, TextBox searchBox)
        {
            Assert.Same(searchBox, FocusManager.GetFocusedElement(window));
            Assert.True(searchBox.IsFocused);
        }

        [Fact]
        public void GameShellEscapeClearsAnActiveSearchButDeclinesWhenAlreadyEmpty()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());

                manager.SearchText = "alph";
                Assert.True(InvokeShortcut(window, Key.Escape, ModifierKeys.None));
                Assert.Equal("", manager.SearchText);

                // Nothing left to clear: Escape should not claim the key, so it stays free
                // for whatever else (like closing a popup) might want it.
                Assert.False(InvokeShortcut(window, Key.Escape, ModifierKeys.None));

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void GameShellF5ReloadsWhenTheCommandCanExecute()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());
                Assert.False(manager.IsBusy);

                Assert.True(InvokeShortcut(window, Key.F5, ModifierKeys.None));
                WpfTestFixture.Pump();

                // BeginLoad -- what ReloadCommand actually runs -- sets IsBusy true
                // synchronously and then waits on a callback that never arrives in this
                // test; that it moved at all is what proves F5 actually reached the command
                // rather than doing nothing.
                Assert.True(manager.IsBusy);

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void GameShellCtrlSStoresWhenThereIsSomethingPendingAndIsANoOpOtherwise()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());

                // Nothing pending yet: StoreCommand cannot execute, so this claims the key
                // (it is still "the store shortcut") without anything actually happening.
                Assert.True(InvokeShortcut(window, Key.S, ModifierKeys.Control));
                Assert.False(manager.IsModified);

                manager.Achievements[0].IsUnlocked = true;
                Assert.True(manager.IsModified);

                Assert.True(InvokeShortcut(window, Key.S, ModifierKeys.Control));
                WpfTestFixture.Pump();

                Assert.False(manager.IsModified);

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void PickerShellCtrlFFocusesAndSelectsTheSearchBox()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, _) = BuildPickerWindow();
                var searchBox = FindByName<TextBox>(window, "_SearchBox");
                Assert.NotNull(searchBox);

                var handled = InvokeShortcut(window, Key.F, ModifierKeys.Control);
                WpfTestFixture.Pump();

                Assert.True(handled);
                AssertFocusMovedTo(window, searchBox);

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void PickerShellEscapeClearsAnActiveSearch()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, library) = BuildPickerWindow();

                library.SearchText = "something";
                Assert.True(InvokeShortcut(window, Key.Escape, ModifierKeys.None));
                Assert.Equal("", library.SearchText);

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void PickerShellUnmodifiedKeysAreNotClaimedAsShortcuts()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, _) = BuildPickerWindow();

                // Plain 'F' (no Control) and plain Enter must fall through untouched, or
                // ordinary typing and the existing per-list Enter-to-launch handling would
                // both lose keystrokes to this handler.
                Assert.False(InvokeShortcut(window, Key.F, ModifierKeys.None));
                Assert.False(InvokeShortcut(window, Key.Enter, ModifierKeys.None));

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        private static (SAM.Game.MainWindow Window, AchievementManagerViewModel Manager) BuildGameWindow()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            SAM.Game.MainWindow window = new(manager)
            {
                ShowInTaskbar = false,
                Left = -32000,
                Top = -32000,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            window.Show();
            WpfTestFixture.Pump();
            return (window, manager);
        }

        private static (SAM.Picker.MainWindow Window, GameLibraryViewModel Library) BuildPickerWindow()
        {
            FakeLibrary steam = new();
            Task<List<GameListEntry>> Loader(CancellationToken ct) => Task.FromResult(new List<GameListEntry>());
            var library = new GameLibraryViewModel(steam, Loader);
            SAM.Picker.MainWindow window = new(library)
            {
                ShowInTaskbar = false,
                Left = -32000,
                Top = -32000,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            window.Show();
            WpfTestFixture.Pump();
            return (window, library);
        }

        private static UserGameStatsSchema BuildAchievementSchema()
        {
            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 0 },
            };
            return new UserGameStatsSchema(definitions, Array.Empty<StatDefinition>());
        }

        /// <summary>
        /// The tab headers carry access keys ("_Achievements", "Statis_tics") and the README
        /// documents Alt+letter as activating them. A ContentPresenter only turns an underscore
        /// into an access key when asked to: RecognizesAccessKey defaults to false, and with the
        /// default the underscore is drawn literally and no key is registered at all.
        /// </summary>
        [Fact]
        public void TabHeadersRegisterTheirAccessKeysInsteadOfDrawingTheUnderscore()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager) = BuildGameWindow();
                manager.Load(BuildAchievementSchema());
                WpfTestFixture.Pump();

                var tabs = FindVisualChildren<TabItem>(window);
                Assert.NotEmpty(tabs);

                foreach (var tab in tabs)
                {
                    // Only headers that actually declare an access key are interesting.
                    if (tab.Header is not string header || header.Contains('_') == false)
                    {
                        continue;
                    }

                    tab.ApplyTemplate();
                    var presenter = FindVisualChildren<ContentPresenter>(tab).Count > 0
                        ? FindVisualChildren<ContentPresenter>(tab)[0]
                        : null;
                    Assert.NotNull(presenter);
                    Assert.True(
                        presenter.RecognizesAccessKey,
                        $"The header \"{header}\" would draw its underscore literally and register no access key.");
                }

                window.Close();
                WpfTestFixture.Pump();
            });
        }

        private static List<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
        {
            List<T> found = new();
            if (root == null)
            {
                return found;
            }

            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                {
                    found.Add(match);
                }

                found.AddRange(FindVisualChildren<T>(child));
            }

            return found;
        }
    }
}
