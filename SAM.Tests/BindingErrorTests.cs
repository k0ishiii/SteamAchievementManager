using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace SAM.Tests
{
    /// <summary>
    /// Realises both shells' windows against fake services, drives them through the states the
    /// templates have to cope with, and fails on any data-binding error WPF reports along the way.
    /// </summary>
    /// <remarks>
    /// WPF does not throw for a broken binding -- a misspelt property, a value the target cannot
    /// take -- it traces it and shows nothing, which is how such a bug ships. Tracing is off unless
    /// a debugger is attached, so this turns it on and listens. Nothing here reaches Steam or the
    /// network: the fakes supply every value, and no achievement icon, capsule or avatar is given
    /// an address to download from.
    /// </remarks>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class BindingErrorTests
    {
        private readonly WpfTestFixture _Fixture;
        private readonly ITestOutputHelper _Output;

        public BindingErrorTests(WpfTestFixture fixture, ITestOutputHelper output)
        {
            this._Fixture = fixture;
            this._Output = output;
        }

        private sealed class BindingErrorListener : TraceListener
        {
            public readonly List<string> Reports = new();

            public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string format, params object[] args)
            {
                this.Record(eventType, id, args == null || args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args));
            }

            public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string message)
            {
                this.Record(eventType, id, message);
            }

            public override void Write(string message)
            {
            }

            public override void WriteLine(string message)
            {
            }

            private void Record(TraceEventType eventType, int id, string message)
            {
                if (eventType > TraceEventType.Warning)
                {
                    return;
                }

                lock (this.Reports)
                {
                    this.Reports.Add($"{eventType} {id}: {message}");
                }
            }
        }

        /// <summary>
        /// Runs <paramref name="body"/> with binding tracing on, returning every error or warning
        /// WPF reported while it ran.
        /// </summary>
        private List<string> CaptureBindingErrors(Action body)
        {
            var listener = new BindingErrorListener();
            var source = PresentationTraceSources.DataBindingSource;
            var previousLevel = source.Switch.Level;

            PresentationTraceSources.Refresh();
            source.Listeners.Add(listener);
            source.Switch.Level = SourceLevels.Warning;
            try
            {
                body();
            }
            finally
            {
                source.Listeners.Remove(listener);
                source.Switch.Level = previousLevel;
            }

            foreach (var report in listener.Reports)
            {
                this._Output.WriteLine(report);
            }

            return listener.Reports;
        }

        private static T FindVisualChild<T>(DependencyObject root, Func<T, bool> predicate = null) where T : DependencyObject
        {
            if (root == null)
            {
                return null;
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match && (predicate == null || predicate(match) == true))
                {
                    return match;
                }

                var found = FindVisualChild(child, predicate);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static UserGameStatsSchema BuildRichSchema(FakeStats steam)
        {
            steam.SeedAchievement("ACH_PLAIN", false);
            steam.SeedAchievement("ACH_DONE", true, new DateTime(2026, 1, 2, 3, 4, 5));
            steam.SeedAchievement("ACH_SECRET", false);
            steam.SeedAchievement("ACH_LOCKED", false);
            steam.SeedGlobalPercentage("ACH_PLAIN", 42.5);
            steam.SeedGlobalPercentage("ACH_SECRET", 1.2);
            steam.SeedInt("kills", 7);
            steam.SeedInt("rank", 3);
            steam.SeedFloat("distance", 12.5f);
            steam.SeedFloat("ratio", 0.5f);

            var achievements = new List<AchievementDefinition>
            {
                new() { Id = "ACH_PLAIN", Name = "Plain", Description = "An ordinary one" },
                new() { Id = "ACH_DONE", Name = "Done", Description = "Already earned" },
                new() { Id = "ACH_SECRET", Name = "Secret", Description = "Hidden until earned", IsHidden = true },
                new() { Id = "ACH_LOCKED", Name = "Protected", Description = "Cannot be changed", Permission = 2 },
            };
            var stats = new List<StatDefinition>
            {
                new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 1000, MaxChange = 50, IncrementOnly = true },
                new IntegerStatDefinition { Id = "rank", DisplayName = "Rank", MinValue = int.MinValue, MaxValue = int.MaxValue, SetByTrustedGameServer = true },
                new FloatStatDefinition { Id = "distance", DisplayName = "Distance", MinValue = 0f, MaxValue = 100f },
                new FloatStatDefinition { Id = "ratio", DisplayName = "Ratio", MinValue = float.MinValue, MaxValue = float.MaxValue, Permission = 2 },
            };
            return new UserGameStatsSchema(achievements, stats);
        }

        [Fact]
        public void TheAchievementManagerWindowBindsWithoutErrorsInEveryState()
        {
            this._Fixture.Invoke(() =>
            {
                var errors = this.CaptureBindingErrors(() =>
                {
                    FakeStats steam = new() { InstallPath = null };
                    var schema = BuildRichSchema(steam);
                    AchievementManagerViewModel manager = new(steam, new FakeDialogService())
                    {
                        RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1),
                    };

                    var window = new SAM.Game.MainWindow(manager)
                    {
                        ShowInTaskbar = false,
                        Left = -32000,
                        Top = -32000,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                    };
                    window.Show();
                    WpfTestFixture.Pump();

                    // Loading, then loaded.
                    manager.Load(schema);
                    WpfTestFixture.Pump();

                    // Staged edits, a validation error, and the editor unlocked.
                    manager.Achievements.First(a => a.Id == "ACH_PLAIN").IsUnlocked = true;
                    manager.AllowStatEditing = true;
                    var statistics = manager.Statistics.ToDictionary(s => s.Id);
                    statistics["kills"].ValueText = "20";
                    statistics["distance"].ValueText = "not a number";
                    manager.RevealHiddenAchievements = true;
                    WpfTestFixture.Pump();

                    // Every sort and filter, then a search that empties both lists.
                    foreach (AchievementSortOrder order in Enum.GetValues(typeof(AchievementSortOrder)))
                    {
                        manager.SortOrder = order;
                        WpfTestFixture.Pump();
                    }

                    foreach (AchievementFilter filter in Enum.GetValues(typeof(AchievementFilter)))
                    {
                        manager.Filter = filter;
                        WpfTestFixture.Pump();
                    }

                    manager.Filter = AchievementFilter.All;
                    manager.SearchText = "nothing matches this";
                    WpfTestFixture.Pump();
                    manager.SearchText = "";

                    // The statistics tab is only realised once it is shown.
                    var tabs = FindVisualChild<TabControl>(window);
                    Assert.NotNull(tabs);
                    for (var i = 0; i < tabs.Items.Count; i++)
                    {
                        tabs.SelectedIndex = i;
                        WpfTestFixture.Pump();
                    }

                    // The "More actions" menu, opened the way a click opens it.
                    var moreActions = (Button)window.FindName("_MoreActionsButton");
                    typeof(SAM.Game.MainWindow)
                        .GetMethod("OnMoreActionsButtonClick", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(window, new object[] { moreActions, new RoutedEventArgs() });
                    WpfTestFixture.Pump();
                    moreActions.ContextMenu.IsOpen = false;
                    WpfTestFixture.Pump();

                    // The status bar's other states: a store in flight, then Steam gone.
                    steam.AutoConfirmStore = false;
                    statistics["distance"].ValueText = 25.5f.ToString(CultureInfo.CurrentCulture);
                    manager.StoreCommand.Execute(null);
                    WpfTestFixture.Pump();
                    steam.SimulateDisconnect();
                    WpfTestFixture.Pump();

                    // Put every edit back first: closing with anything still staged asks, in a
                    // modal message box, whether to discard it -- which would block this thread.
                    manager.Achievements.First(a => a.Id == "ACH_PLAIN").IsUnlocked = false;
                    statistics["kills"].ValueText = 7.ToString(CultureInfo.CurrentCulture);
                    statistics["distance"].ValueText = 12.5f.ToString(CultureInfo.CurrentCulture);
                    Assert.False(manager.IsModified, "Closing now would raise the unstored-changes prompt.");

                    window.Close();
                    WpfTestFixture.Pump();
                });

                Assert.Empty(errors);
            });
        }

        [Fact]
        public void ThePickerWindowBindsWithoutErrorsInEveryState()
        {
            this._Fixture.Invoke(() =>
            {
                var errors = this.CaptureBindingErrors(() =>
                {
                    FakeLibrary steam = new();
                    steam.Add(10, "Alpha");
                    steam.Add(20, "Beta Demo");
                    steam.Add(30, null);

                    Task<List<GameListEntry>> Loader(CancellationToken token) => Task.FromResult(new List<GameListEntry>
                    {
                        new(10, "normal"),
                        new(20, "demo"),
                        new(30, "normal"),
                    });

                    var library = new GameLibraryViewModel(steam, Loader);
                    var window = new SAM.Picker.MainWindow(library)
                    {
                        ShowInTaskbar = false,
                        Left = -32000,
                        Top = -32000,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                    };
                    window.Show();
                    WpfTestFixture.Pump();

                    foreach (GameSortOrder order in Enum.GetValues(typeof(GameSortOrder)))
                    {
                        library.SortOrder = order;
                        WpfTestFixture.Pump();
                    }

                    library.ShowDemos = true;
                    WpfTestFixture.Pump();
                    library.SearchText = "nothing matches this";
                    WpfTestFixture.Pump();
                    library.SearchText = "";
                    library.ShowNormalGames = false;
                    library.ShowDemos = false;
                    WpfTestFixture.Pump();

                    steam.SimulateDisconnect();
                    WpfTestFixture.Pump();

                    window.Close();
                    WpfTestFixture.Pump();
                });

                Assert.Empty(errors);
            });
        }

        /// <summary>
        /// The parts that appear once a game is hidden: the card menu (bound through its placement
        /// target, so only checked when it opens), the banner with its Undo, the status bar's Hidden
        /// games button, and the dialog, full and then empty.
        /// </summary>
        [Fact]
        public void ThePickerBindsWithoutErrorsWhileGamesAreHiddenAndShownAgain()
        {
            this._Fixture.Invoke(() =>
            {
                var errors = this.CaptureBindingErrors(() =>
                {
                    FakeLibrary steam = new();
                    steam.Add(10, "Alpha");
                    steam.Add(20, "Beta");
                    Task<List<GameListEntry>> Loader(CancellationToken token) =>
                        Task.FromResult(new List<GameListEntry> { new(10, "normal"), new(20, "normal") });
                    var library = new GameLibraryViewModel(steam, Loader);
                    var window = new SAM.Picker.MainWindow(library)
                    {
                        ShowInTaskbar = false,
                        Left = -32000,
                        Top = -32000,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                    };
                    window.Show();
                    WpfTestFixture.Pump();

                    var list = (ListBox)window.FindName("_GameList");
                    list.ContextMenu.PlacementTarget = list;
                    list.ContextMenu.IsOpen = true;
                    WpfTestFixture.Pump();
                    list.ContextMenu.IsOpen = false;
                    WpfTestFixture.Pump();

                    library.HideGameCommand.Execute(null);
                    WpfTestFixture.Pump();

                    var dialog = new SAM.Picker.HiddenGamesWindow(new HiddenGamesViewModel(library))
                    {
                        ShowInTaskbar = false,
                        Left = -32000,
                        Top = -32000,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                    };
                    dialog.Show();
                    WpfTestFixture.Pump();
                    ((HiddenGamesViewModel)dialog.DataContext).RestoreAllCommand.Execute(null);
                    WpfTestFixture.Pump();
                    dialog.Close();
                    WpfTestFixture.Pump();

                    window.Close();
                    WpfTestFixture.Pump();
                });

                Assert.Empty(errors);
            });
        }
    }
}
