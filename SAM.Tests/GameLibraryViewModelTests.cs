using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class GameLibraryViewModelTests
    {
        private static GameLibraryViewModel Build(
            FakeLibrary steam,
            IEnumerable<GameListEntry> entries)
        {
            var list = entries.ToList();
            return new GameLibraryViewModel(steam, _ => Task.FromResult(list));
        }

        [Fact]
        public async Task LoadTracksOnlyOwnedGamesAndDefaultsToNormalFilter()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            steam.Add(20, "alpha game");
            steam.Add(30, "Some Demo");
            steam.Add(40, "A Mod");
            steam.Add(50, "Junk App");

            var entries = new List<GameListEntry>
            {
                new(10, "normal"),
                new(20, "normal"),
                new(30, "demo"),
                new(40, "mod"),
                new(50, "junk"),
                new(60, "normal"), // not owned
            };

            var library = Build(steam, entries);
            await library.LoadAsync();

            Assert.Equal(5, library.TotalCount);
            Assert.True(steam.OwnershipQueryCount >= 6);
            Assert.Equal(2, library.DisplayedCount);
            Assert.Equal(new[] { "alpha game", "Zeta Game" }, library.Games.Select(g => g.Name));

            library.Shutdown();
        }

        /// <summary>
        /// Showing a single app by its id narrows the library to that one app, and the count
        /// used to read "Showing 1 of 1 games."
        /// </summary>
        [Fact]
        public async Task TheIdleStatusCountsOneGameInTheSingular()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            steam.Add(20, "alpha game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal"), new GameListEntry(20, "normal") });
            await library.LoadAsync();

            Assert.Equal("Showing 2 of 2 games.", library.Status);

            library.AddGameById("20");

            Assert.Equal("Showing 1 of 1 game.", library.Status);

            library.Shutdown();
        }

        [Fact]
        public async Task SortOrderReordersTheDisplayedGames()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            steam.Add(20, "alpha game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal"), new GameListEntry(20, "normal") });
            await library.LoadAsync();

            library.SortOrder = GameSortOrder.NameDescending;
            Assert.Equal(new[] { "Zeta Game", "alpha game" }, library.Games.Select(g => g.Name));

            library.SortOrder = GameSortOrder.AppId;
            Assert.Equal(new uint[] { 10, 20 }, library.Games.Select(g => g.Id));

            library.Shutdown();
        }

        [Fact]
        public async Task CategoryTogglesWidenAndNarrowTheDisplayedSet()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Normal");
            steam.Add(30, "Demo");
            steam.Add(40, "Mod");
            steam.Add(50, "Junk");
            var entries = new[]
            {
                new GameListEntry(10, "normal"),
                new GameListEntry(30, "demo"),
                new GameListEntry(40, "mod"),
                new GameListEntry(50, "junk"),
            };
            var library = Build(steam, entries);
            await library.LoadAsync();

            Assert.Equal(1, library.DisplayedCount);

            library.ShowDemos = true;
            Assert.Equal(2, library.DisplayedCount);

            library.ShowMods = true;
            library.ShowJunk = true;
            Assert.Equal(4, library.DisplayedCount);

            library.Shutdown();
        }

        [Fact]
        public async Task SearchNarrowsTheListAndFollowsOrClearsSelection()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            steam.Add(20, "alpha game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal"), new GameListEntry(20, "normal") });
            await library.LoadAsync();

            library.SearchText = "zeta";
            Assert.Equal(1, library.DisplayedCount);
            Assert.NotNull(library.SelectedGame);
            Assert.Equal(10u, library.SelectedGame.Id);

            library.SearchText = "nothing matches this";
            Assert.Equal(0, library.DisplayedCount);
            Assert.Null(library.SelectedGame);
            Assert.Equal(2, library.TotalCount);

            library.SearchText = "";
            Assert.Equal(2, library.DisplayedCount);

            library.Shutdown();
        }

        [Fact]
        public async Task AppDataChangedUpdatesNameAndCapsuleOfATrackedGame()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal") });
            await library.LoadAsync();

            steam.Rename(10, "Zeta Game: Remastered", "https://example.invalid/zeta.jpg");

            var renamed = library.Games.First(g => g.Id == 10);
            Assert.Equal("Zeta Game: Remastered", renamed.Name);
            Assert.True(renamed.HasCapsule);

            library.Shutdown();
        }

        [Fact]
        public async Task LaunchCommandRaisesLaunchRequestedForTheSelection()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal") });
            await library.LoadAsync();

            var launched = 0;
            library.LaunchRequested += _ => launched++;
            library.SelectedGame = library.Games.First();

            library.LaunchCommand.Execute(null);

            Assert.Equal(1, launched);
            library.Shutdown();
        }

        /// <summary>
        /// The game window takes a moment to appear, so a double-click that seems not to have
        /// worked gets a second one. That used to open the same game in two windows, each
        /// storing on its own.
        /// </summary>
        [Fact]
        public async Task OpeningTheSameGameAgainStraightAwayIsTakenAsTheSameRequest()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            steam.Add(20, "Alpha Game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal"), new GameListEntry(20, "normal") });
            library.RelaunchCooldownForTesting = TimeSpan.FromHours(1);
            await library.LoadAsync();

            var launched = new List<uint>();
            library.LaunchRequested += game => launched.Add(game.Id);
            var zeta = library.Games.Single(g => g.Id == 10);
            var alpha = library.Games.Single(g => g.Id == 20);

            library.LaunchCommand.Execute(zeta);
            library.LaunchCommand.Execute(zeta);
            Assert.Equal(new uint[] { 10 }, launched);

            // A different game is a different request, cooldown or not.
            library.LaunchCommand.Execute(alpha);
            Assert.Equal(new uint[] { 10, 20 }, launched);
            library.Shutdown();
        }

        /// <summary>
        /// The cooldown is for a launch that worked and simply has not shown its window yet. One
        /// that failed -- with an error on screen saying so -- has to be retryable at once.
        /// </summary>
        [Fact]
        public async Task ALaunchThatFailedCanBeTriedAgainStraightAway()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal") });
            library.RelaunchCooldownForTesting = TimeSpan.FromHours(1);
            await library.LoadAsync();

            var launched = 0;
            library.LaunchRequested += _ => launched++;
            var zeta = library.Games.Single();

            library.LaunchCommand.Execute(zeta);
            library.ReportLaunchFailed(zeta);
            library.LaunchCommand.Execute(zeta);

            Assert.Equal(2, launched);
            library.Shutdown();
        }

        [Fact]
        public async Task TheSameGameCanBeOpenedAgainOnceTheCooldownHasPassed()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal") });
            library.RelaunchCooldownForTesting = TimeSpan.Zero;
            await library.LoadAsync();

            var launched = 0;
            library.LaunchRequested += _ => launched++;
            var zeta = library.Games.Single();

            library.LaunchCommand.Execute(zeta);
            library.LaunchCommand.Execute(zeta);

            Assert.Equal(2, launched);
            library.Shutdown();
        }

        [Fact]
        public async Task CatalogueFailureIsReportedAndFallsBackToSpacewar()
        {
            FakeLibrary steam = new();
            steam.Add(480, "Spacewar");

            var errors = new List<string>();
            GameLibraryViewModel library = new(
                steam,
                _ => Task.FromException<List<GameListEntry>>(new InvalidOperationException("no network")));
            library.ErrorRaised += errors.Add;

            await library.LoadAsync();

            Assert.Single(errors);
            Assert.Contains("no network", errors[0]);
            Assert.Equal(1, library.TotalCount);
            Assert.Equal(480u, library.Games[0].Id);
            Assert.False(library.IsLoading);
            Assert.True(library.RefreshCommand.CanExecute(null));

            library.Shutdown();
        }

        [Fact]
        public async Task DisconnectGatesCommandsAndPreservesTheMessageThroughFiltering()
        {
            FakeLibrary steam = new();
            for (uint i = 0; i < 10; i++)
            {
                steam.Add(940000 + i, "Game " + i);
            }
            var entries = Enumerable.Range(0, 10).Select(i => new GameListEntry((uint)(940000 + i), "normal"));

            var library = Build(steam, entries);
            await library.LoadAsync();
            library.SelectedGame = library.Games.FirstOrDefault();

            Assert.True(library.IsSteamConnected);
            Assert.True(library.RefreshCommand.CanExecute(null));
            Assert.True(library.LaunchCommand.CanExecute(null));
            Assert.True(library.AddGameCommand.CanExecute(null));

            var notified = new List<string>();
            library.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

            steam.SimulateDisconnect();

            Assert.False(library.IsSteamConnected);
            Assert.True(library.IsSteamDisconnected);
            Assert.Contains(nameof(library.IsSteamConnected), notified);
            Assert.Contains(nameof(library.IsSteamDisconnected), notified);
            Assert.Equal(library.DisconnectedMessage, library.Status);

            Assert.False(library.RefreshCommand.CanExecute(null));
            Assert.False(library.LaunchCommand.CanExecute(null));
            Assert.False(library.AddGameCommand.CanExecute(null));

            // A filter change must not overwrite the disconnect message with a game count.
            library.SearchText = "Game";
            Assert.Equal(library.DisconnectedMessage, library.Status);

            library.Shutdown();
        }

        [Fact]
        public async Task ApplyFilterRaisesExactlyOneCollectionChangedPerFilterChange()
        {
            // Regression coverage for the batching fix: rebuilding the filtered view used to
            // Clear() then Add() every survivor, firing one event per item. It must now fire
            // exactly one Reset, regardless of how many games are in the library.
            const int total = 5000;
            FakeLibrary steam = new();
            var entries = new List<GameListEntry>(total);
            for (uint i = 0; i < total; i++)
            {
                steam.Add(i, $"Game {i:D4}");
                entries.Add(new GameListEntry(i, "normal"));
            }

            var library = Build(steam, entries);
            await library.LoadAsync();
            Assert.Equal(total, library.Games.Count);

            var events = new List<NotifyCollectionChangedAction>();
            library.Games.CollectionChanged += (_, e) => events.Add(e.Action);

            library.SearchText = "Game 123";
            Assert.Single(events);
            Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);

            var expected = Enumerable.Range(0, total).Count(i =>
            {
                var name = $"Game {i:D4}";
                var idText = i.ToString(CultureInfo.InvariantCulture);
                return name.IndexOf("Game 123", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       idText.StartsWith("Game 123", StringComparison.Ordinal);
            });
            Assert.Equal(expected, library.Games.Count);

            events.Clear();
            foreach (var partial in new[] { "G", "Ga", "Gam", "Game", "Game ", "Game 1" })
            {
                library.SearchText = partial;
            }
            Assert.Equal(6, events.Count);
            Assert.All(events, a => Assert.Equal(NotifyCollectionChangedAction.Reset, a));

            library.Shutdown();
        }

        // ============================ active account ============================

        [Fact]
        public void TheBadgeShowsSteamsPersonaNameAndAvatarForTheAccountTheLibraryOpenedWith()
        {
            var avatar = FakeSteamAccount.TestAvatar(FakeSteamAccount.DefaultSteamId);
            FakeLibrary steam = new() { PersonaName = "Alice", AvatarReader = _ => AvatarRead.Of(avatar) };
            var library = Build(steam, Enumerable.Empty<GameListEntry>());

            Assert.Equal(FakeSteamAccount.DefaultSteamId, library.ActiveSteamId);
            Assert.Equal(SteamAccountState.Ready, library.Account.State);
            Assert.Equal("Alice", library.Account.DisplayName);
            Assert.Same(avatar, library.Account.Avatar);

            library.Shutdown();
        }

        /// <summary>
        /// The list belongs to the account the library opened with. Once Steam answers for another
        /// account, launching or refreshing from it would mix the two, so the library stops and says why.
        /// </summary>
        [Fact]
        public void AnAccountSwitchSeenByTheBadgeTakesTheLibraryOffline()
        {
            FakeLibrary steam = new();
            var library = Build(steam, Enumerable.Empty<GameListEntry>());

            steam.SignedInSteamId = FakeSteamAccount.DefaultSteamId + 1;
            for (var i = 0; i < SteamAccountViewModel.PollInterval * 2; i++)
            {
                library.RunCallbacks();
            }

            Assert.Equal(SteamAccountState.AccountChanged, library.Account.State);
            Assert.False(library.IsSteamConnected);
            Assert.Equal(GameLibraryViewModel._AccountChangedMessage, library.DisconnectedMessage);
            Assert.Equal(GameLibraryViewModel._AccountChangedMessage, library.Status);
            Assert.False(library.RefreshCommand.CanExecute(null));

            library.Shutdown();
        }

        [Fact]
        public void ShuttingTheLibraryDownStopsTheBadgeListeningToSteam()
        {
            var avatar = FakeSteamAccount.TestAvatar(FakeSteamAccount.DefaultSteamId);
            FakeLibrary steam = new() { AvatarReader = _ => AvatarRead.Of(avatar) };
            var library = Build(steam, Enumerable.Empty<GameListEntry>());
            library.Shutdown();
            var reads = steam.AvatarReads;

            steam.RaisePersonaStateChanged(FakeSteamAccount.DefaultSteamId, PersonaChangeFlags.Avatar);

            Assert.Equal(reads, steam.AvatarReads);
        }
        [Fact]
        public async Task AnEmptyListCausedByTheSearchSaysSoRatherThanClaimingNoGamesWereFound()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            steam.Add(20, "alpha game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal"), new GameListEntry(20, "normal") });
            await library.LoadAsync();

            library.SearchText = "nothing like this exists";

            Assert.Equal(0, library.DisplayedCount);
            Assert.Equal("Nothing matches", library.EmptyTitle);
            Assert.Contains("nothing like this exists", library.EmptyDetail);
            Assert.Contains("Esc", library.EmptyDetail);

            library.Shutdown();
        }

        [Fact]
        public async Task AnEmptyListCausedByTheCategoryFiltersPointsAtTheCategories()
        {
            // Demos, mods and junk are all off by default, so a library of nothing but demos
            // shows nothing at all. Telling that user to change their search would be wrong --
            // there is no search, and the games are right there behind a category toggle.
            FakeLibrary steam = new();
            steam.Add(30, "Some Demo");
            steam.Add(31, "Another Demo");
            var library = Build(steam, new[] { new GameListEntry(30, "demo"), new GameListEntry(31, "demo") });
            await library.LoadAsync();

            Assert.Equal(2, library.TotalCount);
            Assert.Equal(0, library.DisplayedCount);
            Assert.Equal("Nothing matches", library.EmptyTitle);
            Assert.Contains("category", library.EmptyDetail);
            Assert.StartsWith("Each of your 2 games is", library.EmptyDetail);

            // And turning the category on is in fact what fixes it.
            library.ShowDemos = true;
            Assert.Equal(2, library.DisplayedCount);

            library.Shutdown();
        }

        [Fact]
        public async Task ASearchThatOnlyMatchesHiddenCategoriesNamesBothHalvesOfTheProblem()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Portal");
            steam.Add(30, "Portal Demo");
            var library = Build(steam, new[] { new GameListEntry(10, "normal"), new GameListEntry(30, "demo") });
            await library.LoadAsync();

            library.SearchText = "Demo";

            Assert.Equal(0, library.DisplayedCount);
            Assert.Contains("Demo", library.EmptyDetail);
            Assert.Contains("category", library.EmptyDetail);

            // One match is one game, in the singular: this used to read "1 match ... but sit in".
            Assert.StartsWith("1 game matches", library.EmptyDetail);

            library.Shutdown();
        }

        [Fact]
        public async Task ALibraryThatCameBackEmptyIsNotBlamedOnASearch()
        {
            FakeLibrary steam = new();
            var library = Build(steam, Array.Empty<GameListEntry>());
            await library.LoadAsync();

            Assert.Equal(0, library.TotalCount);
            Assert.Equal("No games found", library.EmptyTitle);
            Assert.DoesNotContain("search", library.EmptyDetail, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Refresh", library.EmptyDetail);

            library.Shutdown();
        }

        [Fact]
        public async Task TheEmptyStateIsReReadWheneverTheFilterChanges()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Zeta Game");
            var library = Build(steam, new[] { new GameListEntry(10, "normal") });
            await library.LoadAsync();

            List<string> raised = new();
            library.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            library.SearchText = "no match at all";

            Assert.Contains(nameof(library.EmptyTitle), raised);
            Assert.Contains(nameof(library.EmptyDetail), raised);

            library.Shutdown();
        }

        /// <summary>
        /// Zero is not an app, and an app id is a run of digits -- not a number in the user's
        /// regional format, where "4,80" or "4.80" might otherwise read as something.
        /// </summary>
        [Theory]
        [InlineData("0")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("abc")]
        [InlineData("-480")]
        [InlineData("+480")]
        [InlineData("4,80")]
        [InlineData("4.80")]
        [InlineData("4294967296")]
        public void AddingAGameByAnIdThatIsNotOneIsRefusedWithoutAskingSteam(string text)
        {
            FakeLibrary steam = new();
            steam.Add(480, "Spacewar");
            var library = Build(steam, Array.Empty<GameListEntry>());
            var errors = new List<string>();
            library.ErrorRaised += errors.Add;

            library.AddGameById(text);

            Assert.Equal(new[] { "Please enter a valid game ID." }, errors);
            Assert.Equal(0, steam.OwnershipQueryCount);
            Assert.Equal(0, library.TotalCount);
        }

        [Theory]
        [InlineData("480")]
        [InlineData(" 480 ")]
        [InlineData("0480")]
        public void AddingAGameByIdToleratesSurroundingSpaceAndLeadingZeros(string text)
        {
            FakeLibrary steam = new();
            steam.Add(480, "Spacewar");
            var library = Build(steam, Array.Empty<GameListEntry>());

            using (new CultureScope("it-IT"))
            {
                library.AddGameById(text);
            }

            Assert.Equal(480u, Assert.Single(library.Games).Id);
        }

        /// <summary>
        /// The scan yields to the message loop as it goes, which is where the callback pump runs
        /// and notices Steam has gone. It used to carry on regardless, putting the rest of a
        /// catalogue that runs to tens of thousands of entries through ownership queries against
        /// a pipe that could no longer answer any of them.
        /// </summary>
        [Fact]
        public async Task TheOwnershipScanStopsOnceSteamHasDisconnected()
        {
            FakeLibrary steam = new();
            const int catalogueSize = 5000;
            var entries = Enumerable.Range(1, catalogueSize).Select(i => new GameListEntry((uint)i, "normal")).ToList();
            var library = Build(steam, entries);

            steam.OwnershipQueried = appId =>
            {
                if (appId == 50)
                {
                    steam.SimulateDisconnect();

                    // Long enough that the scan reaches its next yield point straight after.
                    System.Threading.Thread.Sleep(30);
                }
            };

            await library.LoadAsync();

            Assert.True(
                steam.OwnershipQueryCount < 100,
                $"{steam.OwnershipQueryCount} of {catalogueSize} ownership queries went to a disconnected Steam.");
            Assert.Equal(library.DisconnectedMessage, library.Status);
            Assert.False(library.IsLoading);

            library.Shutdown();
        }

        /// <summary>
        /// The ownership scan hands the thread back every eight milliseconds and used to count on
        /// in the status line at every one of those slices: a layout and a repaint each time, 184
        /// of them for the published catalogue of about 97,000 games. Counting on every tenth of a
        /// second instead took about a twelfth off the scan (1.66 to 1.53 s, median of 12 starts),
        /// and the scan still yields at every slice.
        /// </summary>
        [Fact]
        public async Task TheScanCountsOnAtMostEveryTenthOfASecondWhileStillYieldingEverySlice()
        {
            FakeLibrary steam = new();

            // A pipe slow enough to cut a few thousand queries into many slices.
            steam.OwnershipQueried = _ =>
            {
                var until = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 10000);
                while (Stopwatch.GetTimestamp() < until)
                {
                }
            };
            var library = Build(steam, Enumerable.Range(1, 4000).Select(i => new GameListEntry((uint)i, "normal")));

            var yields = 0;
            library.YieldBetweenSlices = () =>
            {
                yields++;
                return Task.CompletedTask;
            };

            var clock = Stopwatch.StartNew();
            List<double> counted = new();
            library.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GameLibraryViewModel.Status) &&
                    library.Status.StartsWith("Checking game ownership", StringComparison.Ordinal) == true)
                {
                    counted.Add(clock.Elapsed.TotalMilliseconds);
                }
            };

            await library.LoadAsync();

            Assert.True(counted.Count >= 2, "The status line counted on " + counted.Count + " times.");
            Assert.True(yields > counted.Count, yields + " yields for " + counted.Count + " counts.");
            for (var i = 1; i < counted.Count; i++)
            {
                var gap = counted[i] - counted[i - 1];
                Assert.True(gap >= 99.0, "The status line counted on again after " + gap + " ms.");
            }

            library.Shutdown();
        }
    }
}
