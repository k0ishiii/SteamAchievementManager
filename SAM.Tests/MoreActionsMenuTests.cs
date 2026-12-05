using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The achievement manager's "More actions" dropdown, which is the only way into snapshot
    /// export and import.
    /// </summary>
    /// <remarks>
    /// A left-click opens it from code, which skips what the context-menu service does on a
    /// right-click -- including pointing the menu at its button. The menu takes its DataContext
    /// from that placement target, and the ElementName binding meant to supply it never resolved
    /// (a ContextMenu is outside the window's name scope), so the menu opened with a null
    /// DataContext and both items bound to no command: clicking Export or Import did nothing.
    /// </remarks>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class MoreActionsMenuTests
    {
        private readonly WpfTestFixture _Fixture;

        public MoreActionsMenuTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static readonly MethodInfo _OnMoreActionsButtonClick =
            typeof(SAM.Game.MainWindow).GetMethod("OnMoreActionsButtonClick", BindingFlags.NonPublic | BindingFlags.Instance);

        private static (SAM.Game.MainWindow Window, AchievementManagerViewModel Manager, FakeDialogService Dialogs) Build()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            FakeDialogService dialogs = new();
            AchievementManagerViewModel manager = new(steam, dialogs);

            SAM.Game.MainWindow window = new(manager)
            {
                ShowInTaskbar = false,
                Left = -32000,
                Top = -32000,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            window.Show();
            WpfTestFixture.Pump();

            // After Show: showing the window starts a load, which only a schema arriving ends.
            manager.Load(new SAM.Core.Steam.Schema.UserGameStatsSchema(
                new[] { new SAM.Core.Steam.Schema.AchievementDefinition { Id = "ACH_A", Name = "Alpha" } },
                System.Array.Empty<SAM.Core.Steam.Schema.StatDefinition>()));
            WpfTestFixture.Pump();
            return (window, manager, dialogs);
        }

        [Fact]
        public void AClickOpensTheMenuWiredToTheManagersSnapshotCommands()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager, _) = Build();
                var button = (Button)window.FindName("_MoreActionsButton");
                Assert.NotNull(button);
                var menu = button.ContextMenu;

                _OnMoreActionsButtonClick.Invoke(window, new object[] { button, new RoutedEventArgs() });
                WpfTestFixture.Pump();

                Assert.True(menu.IsOpen);
                Assert.Same(button, menu.PlacementTarget);
                Assert.Same(manager, menu.DataContext);

                var items = menu.Items.OfType<MenuItem>().ToList();
                Assert.Equal(2, items.Count);
                Assert.Same(manager.ExportSnapshotCommand, items[0].Command);
                Assert.Same(manager.ImportSnapshotCommand, items[1].Command);

                menu.IsOpen = false;
                window.Close();
                WpfTestFixture.Pump();
            });
        }

        [Fact]
        public void ChoosingExportFromTheMenuActuallyReachesTheExport()
        {
            this._Fixture.Invoke(() =>
            {
                var (window, manager, dialogs) = Build();
                var button = (Button)window.FindName("_MoreActionsButton");

                _OnMoreActionsButtonClick.Invoke(window, new object[] { button, new RoutedEventArgs() });
                WpfTestFixture.Pump();

                // The fake answers the save dialog with "cancelled", so nothing is written; that
                // the dialog was asked for at all is what proves the item reached the command.
                var export = button.ContextMenu.Items.OfType<MenuItem>().First();
                Assert.True(export.Command.CanExecute(export.CommandParameter));
                export.Command.Execute(export.CommandParameter);
                WpfTestFixture.Pump();

                Assert.Single(dialogs.SaveFilePrompts);

                button.ContextMenu.IsOpen = false;
                window.Close();
                WpfTestFixture.Pump();
            });
        }
    }
}
