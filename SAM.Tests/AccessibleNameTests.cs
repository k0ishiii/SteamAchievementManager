using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Every control a screen reader can land on says what it is. A button whose content is an
    /// icon beside some text has no name of its own for UI Automation, and "Store changes",
    /// "Reload", "Unlock all" and the rest were announced as an unnamed button.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class AccessibleNameTests
    {
        private readonly WpfTestFixture _Fixture;

        public AccessibleNameTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var grandchild in VisualDescendants(child))
                {
                    yield return grandchild;
                }
            }
        }

        private static string NameOf(UIElement element)
        {
            return UIElementAutomationPeer.CreatePeerForElement(element)?.GetName() ?? "";
        }

        /// <summary>Each visible button with no name, described by its tooltip so it can be found.</summary>
        private static List<string> UnnamedButtons(DependencyObject root)
        {
            return VisualDescendants(root)
                .OfType<ButtonBase>()
                .Where(button => button.IsVisible == true && string.IsNullOrWhiteSpace(NameOf(button)) == true)
                .Select(button => button.GetType().Name + ": " + (button.ToolTip as string ?? "(no tooltip)"))
                .ToList();
        }

        [Fact]
        public void EveryVisibleButtonInTheManagerWindowHasAName()
        {
            this._Fixture.Invoke(() =>
            {
                FakeStats steam = new() { InstallPath = null };
                steam.SeedAchievement("ACH_PLAIN", false);
                steam.SeedAchievement("ACH_SECRET", false);
                steam.SeedInt("kills", 3);
                AchievementManagerViewModel manager = new(steam, new FakeDialogService());

                var window = new SAM.Game.MainWindow(manager)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                try
                {
                    manager.Load(new UserGameStatsSchema(
                        new List<AchievementDefinition>
                        {
                            new() { Id = "ACH_PLAIN", Name = "Plain", Description = "An ordinary one" },
                            new() { Id = "ACH_SECRET", Name = "Secret", Description = "Hidden until earned", IsHidden = true },
                        },
                        new List<StatDefinition>
                        {
                            new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 100 },
                        }));
                    WpfTestFixture.Pump();

                    var unnamed = UnnamedButtons(window);

                    // The statistics tab's controls only exist while it is the one shown.
                    var tabs = VisualDescendants(window).OfType<TabControl>().First();
                    tabs.SelectedIndex = 1;
                    WpfTestFixture.Pump();
                    unnamed.AddRange(UnnamedButtons(window));

                    var moreActions = (Button)window.FindName("_MoreActionsButton");
                    unnamed.AddRange(moreActions.ContextMenu.Items
                        .OfType<MenuItem>()
                        .Where(item => string.IsNullOrWhiteSpace(NameOf(item)) == true)
                        .Select(item => "MenuItem: " + (item.ToolTip as string ?? "(no tooltip)")));

                    Assert.Empty(unnamed);
                }
                finally
                {
                    window.Close();
                    WpfTestFixture.Pump();
                }
            });
        }

        [Fact]
        public void EveryVisibleButtonInThePickerWindowHasAName()
        {
            this._Fixture.Invoke(() =>
            {
                FakeLibrary steam = new();
                steam.Add(10, "Alpha");
                Task<List<GameListEntry>> Loader(CancellationToken token) =>
                    Task.FromResult(new List<GameListEntry> { new(10, "normal") });

                var window = new SAM.Picker.MainWindow(new GameLibraryViewModel(steam, Loader))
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
                    Assert.Empty(UnnamedButtons(window));
                }
                finally
                {
                    window.Close();
                    WpfTestFixture.Pump();
                }
            });
        }

        /// <summary>
        /// With a game hidden the status bar gains its Hidden games button and the banner its Undo;
        /// the card menu's items are read out too, as nothing in them is a plain caption.
        /// </summary>
        [Fact]
        public void EveryButtonAndCardMenuItemInThePickerHasANameWhileAGameIsHidden()
        {
            this._Fixture.Invoke(() =>
            {
                FakeLibrary steam = new();
                steam.Add(10, "Alpha");
                steam.Add(20, "Beta");
                Task<List<GameListEntry>> Loader(CancellationToken token) =>
                    Task.FromResult(new List<GameListEntry> { new(10, "normal"), new(20, "normal") });
                GameLibraryViewModel library = new(steam, Loader);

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
                    library.HideGame(library.Games[0]);
                    WpfTestFixture.Pump();

                    var unnamed = UnnamedButtons(window);
                    var list = (ListBox)window.FindName("_GameList");
                    unnamed.AddRange(list.ContextMenu.Items
                        .OfType<MenuItem>()
                        .Where(item => string.IsNullOrWhiteSpace(NameOf(item)) == true)
                        .Select(item => "MenuItem: " + (item.ToolTip as string ?? "(no tooltip)")));

                    Assert.Empty(unnamed);
                }
                finally
                {
                    window.Close();
                    WpfTestFixture.Pump();
                }
            });
        }

        [Fact]
        public void EveryButtonInTheHiddenGamesDialogHasANameWithGamesOrWithout()
        {
            this._Fixture.Invoke(() =>
            {
                FakeLibrary steam = new();
                steam.Add(10, "Alpha");
                SAM.Core.Settings.HiddenGameList hidden = new();
                hidden.Hide(10);
                hidden.Hide(777);
                GameLibraryViewModel library = new(
                    steam,
                    _ => Task.FromResult(new List<GameListEntry> { new(10, "normal") }),
                    null,
                    hidden);
                SAM.Core.ViewModels.HiddenGamesViewModel model = new(library);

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
                    Assert.Empty(UnnamedButtons(dialog));

                    model.RestoreAllCommand.Execute(null);
                    WpfTestFixture.Pump();
                    Assert.Empty(UnnamedButtons(dialog));
                }
                finally
                {
                    dialog.Close();
                    WpfTestFixture.Pump();
                }
            });
        }
    }
}
