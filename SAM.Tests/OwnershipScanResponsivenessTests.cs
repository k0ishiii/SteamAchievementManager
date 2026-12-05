using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The picker's ownership scan runs on the UI thread -- the Steam calls cannot leave it -- and
    /// hands the thread back between slices so the window keeps painting and answering. How it
    /// hands it back decides whether anything else actually gets a turn.
    /// </summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class OwnershipScanResponsivenessTests
    {
        private readonly WpfTestFixture _Fixture;

        public OwnershipScanResponsivenessTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        /// <summary>
        /// Task.Yield posts the rest of the scan through the dispatcher's synchronization context,
        /// at Normal priority -- above rendering, above input, and above the Input-priority timer
        /// that pumps Steam's callbacks. So every slice went straight on to the next, and until the
        /// whole catalogue was through, the window neither repainted nor took input, and a
        /// disconnect could not be noticed. The work queued at Input priority here stands in for
        /// all three.
        /// </summary>
        [Fact]
        public void InputPriorityWorkRunsBetweenSlicesOfTheScanNotAfterIt()
        {
            this._Fixture.Invoke(() =>
            {
                const int count = 60;
                var entries = Enumerable.Range(1, count).Select(i => new GameListEntry((uint)i, "normal")).ToList();

                FakeLibrary steam = new();
                var queried = 0;
                var queriedWhenInputRan = -1;
                steam.OwnershipQueried = _ =>
                {
                    queried++;
                    if (queried == 1)
                    {
                        Dispatcher.CurrentDispatcher.BeginInvoke(
                            DispatcherPriority.Input,
                            new Action(() => queriedWhenInputRan = queried));
                    }

                    // A slow pipe, so the scan really is cut into several slices.
                    Thread.Sleep(1);
                };

                var library = new GameLibraryViewModel(steam, _ => Task.FromResult(entries));
                var window = new SAM.Picker.MainWindow(library)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };

                // Showing the window starts the load.
                window.Show();
                var deadline = Environment.TickCount64 + 30000;
                while (library.IsLoading == true && Environment.TickCount64 < deadline)
                {
                    WpfTestFixture.Pump();
                }

                Assert.False(library.IsLoading);
                Assert.Equal(count, queried);
                Assert.InRange(queriedWhenInputRan, 1, count - 1);

                window.Close();
                WpfTestFixture.Pump();
            });
        }
    }
}
