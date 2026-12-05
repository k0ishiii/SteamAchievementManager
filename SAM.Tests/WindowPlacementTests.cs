using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using SAM.UI;
using SAM.UI.Interop;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Where a window opens that the application asks to be centred on screen.
    /// </summary>
    /// <remarks>
    /// WPF centres such a window on the work area of the monitor under the mouse without
    /// asking whether it fits, so a window taller than the work area opened with its title bar
    /// above the top of the screen. A 1080p display at 150 % scaling leaves a work area of about
    /// 1280 by 688 units; the achievement manager asks for 1120 by 760 and the picker for 1080 by
    /// 720, so both opened with part or all of their title bar out of reach.
    /// </remarks>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class WindowPlacementTests
    {
        private const double _Tolerance = 1.0;

        private readonly WpfTestFixture _Fixture;

        public WindowPlacementTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        private static ThemedWindow Window(double width, double height, WindowStartupLocation location)
        {
            return new ThemedWindow
            {
                Width = width,
                Height = height,
                MinWidth = 200,
                MinHeight = 150,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = location,
            };
        }

        [Fact]
        public void ACentredWindowLargerThanTheWorkAreaOpensInsideIt()
        {
            this._Fixture.Invoke(() =>
            {
                // Larger than every monitor together, so larger than any one work area.
                var window = Window(
                    SystemParameters.VirtualScreenWidth + 400,
                    SystemParameters.VirtualScreenHeight + 400,
                    WindowStartupLocation.CenterScreen);
                window.Show();
                try
                {
                    WpfTestFixture.Pump();
                    var workArea = MonitorWorkArea.Of(window);
                    Assert.False(workArea.IsEmpty, "No work area for the window's monitor.");

                    var bounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
                    Assert.True(
                        bounds.Top >= workArea.Top - _Tolerance,
                        $"The window opened at {bounds}, its top above the work area {workArea}.");
                    Assert.True(
                        bounds.Left >= workArea.Left - _Tolerance,
                        $"The window opened at {bounds}, its left edge outside the work area {workArea}.");
                    Assert.True(
                        bounds.Bottom <= workArea.Bottom + _Tolerance,
                        $"The window opened at {bounds}, its bottom below the work area {workArea}.");
                    Assert.True(
                        bounds.Right <= workArea.Right + _Tolerance,
                        $"The window opened at {bounds}, its right edge outside the work area {workArea}.");
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [Fact]
        public void ACentredWindowThatFitsKeepsItsSizeAndIsCentred()
        {
            this._Fixture.Invoke(() =>
            {
                var window = Window(400, 300, WindowStartupLocation.CenterScreen);
                window.Show();
                try
                {
                    WpfTestFixture.Pump();
                    var workArea = MonitorWorkArea.Of(window);
                    Assert.False(workArea.IsEmpty, "No work area for the window's monitor.");

                    Assert.Equal(400, window.ActualWidth, _Tolerance);
                    Assert.Equal(300, window.ActualHeight, _Tolerance);
                    Assert.Equal(workArea.Left + ((workArea.Width - 400) / 2), window.Left, _Tolerance);
                    Assert.Equal(workArea.Top + ((workArea.Height - 300) / 2), window.Top, _Tolerance);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        /// <summary>
        /// The fit only covers a themed window that asks to be centred at a set size, so both
        /// shells must stay one: a shell that stopped being one would open off screen again.
        /// </summary>
        [Fact]
        public void BothShellsAreCentredThemedWindowsOfASetSize()
        {
            this._Fixture.Invoke(() =>
            {
                FakeLibrary library = new();
                Task<List<GameListEntry>> Loader(CancellationToken token) =>
                    Task.FromResult(new List<GameListEntry>());
                FakeStats steam = new() { InstallPath = null };

                Window[] shells =
                {
                    new SAM.Picker.MainWindow(new GameLibraryViewModel(library, Loader)),
                    new SAM.Game.MainWindow(new AchievementManagerViewModel(steam, new FakeDialogService())),
                };

                foreach (var shell in shells)
                {
                    var name = shell.GetType().FullName;
                    Assert.IsAssignableFrom<ThemedWindow>(shell);
                    Assert.True(
                        shell.WindowStartupLocation == WindowStartupLocation.CenterScreen,
                        $"{name} no longer asks to be centred on screen.");
                    Assert.False(double.IsNaN(shell.Width), $"{name} has no set width.");
                    Assert.False(double.IsNaN(shell.Height), $"{name} has no set height.");
                    Assert.True(shell.MinWidth > 0 && shell.MinHeight > 0, $"{name} has no minimum size.");
                }
            });
        }

        /// <summary>
        /// A window placed by hand stays where it was put, at the size it was given: the tests
        /// park windows far off screen this way, and a shell that chose a place meant it.
        /// </summary>
        [Fact]
        public void AWindowPlacedByHandIsLeftWhereAndAsItWasPut()
        {
            this._Fixture.Invoke(() =>
            {
                // Taller than the work area, but not beyond the screen and its borders, which
                // Windows itself would cut any window down to.
                var height = SystemParameters.WorkArea.Height + 16;
                var window = Window(400, height, WindowStartupLocation.Manual);
                window.Left = -32000;
                window.Top = -32000;
                window.Show();
                try
                {
                    WpfTestFixture.Pump();

                    Assert.Equal(-32000, window.Left, _Tolerance);
                    Assert.Equal(-32000, window.Top, _Tolerance);
                    Assert.Equal(height, window.ActualHeight, _Tolerance);
                }
                finally
                {
                    window.Close();
                }
            });
        }
    }
}
