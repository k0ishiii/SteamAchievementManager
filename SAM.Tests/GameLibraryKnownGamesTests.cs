using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The picker shows the games the last complete check found before checking the whole game list
    /// again. Testers found 9.0.0 slow to open: the list appeared only after asking Steam about every
    /// one of about 97,000 apps. Showing the known games first must not show a game Steam does not
    /// confirm, lose a game the full check finds, or keep a list the check did not finish.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class GameLibraryKnownGamesTests
    {
        private const ulong _Account = FakeSteamAccount.DefaultSteamId;

        private static FakeLibrary SteamOwning(params (uint Id, string Name)[] games)
        {
            FakeLibrary steam = new();
            foreach (var (id, name) in games)
            {
                steam.Add(id, name);
            }

            return steam;
        }

        private static List<GameListEntry> Entries(params uint[] ids) => ids.Select(id => new GameListEntry(id, "normal")).ToList();

        private static TaskCompletionSource<List<GameListEntry>> PendingCatalogue() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        [Fact]
        public async Task TheGamesFoundLastTimeAreShownBeforeTheGameListHasArrived()
        {
            var steam = SteamOwning((10, "Alpha"), (20, "Beta"), (30, "Gamma"));
            FakeOwnedGameStore store = new();
            store.Lists[_Account] = Entries(10, 20);
            var catalogue = PendingCatalogue();
            GameLibraryViewModel library = new(steam, _ => catalogue.Task, store, null);

            var loading = library.LoadAsync();

            Assert.Equal(new[] { "Alpha", "Beta" }, library.Games.Select(g => g.Name));
            Assert.True(library.IsLoading);
            Assert.False(library.IsWaitingForGames);
            Assert.Equal("Checking for new games\u2026", library.Status);

            catalogue.SetResult(Entries(10, 20, 30, 40));
            await loading;

            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, library.Games.Select(g => g.Name));
            Assert.Equal("Showing 3 of 3 games.", library.Status);
            library.Shutdown();
        }

        /// <summary>
        /// The saved list only says what to ask about first. A game on it that Steam no longer says
        /// the account owns (refunded, or a free weekend over) is never shown.
        /// </summary>
        [Fact]
        public async Task AGameFoundLastTimeThatSteamNoLongerConfirmsIsNeitherShownNorKept()
        {
            var steam = SteamOwning((10, "Alpha"));
            FakeOwnedGameStore store = new();
            store.Lists[_Account] = Entries(10, 99);
            var catalogue = PendingCatalogue();
            GameLibraryViewModel library = new(steam, _ => catalogue.Task, store, null);

            var loading = library.LoadAsync();
            Assert.Equal(new[] { 10u }, library.Games.Select(g => g.Id));

            catalogue.SetResult(Entries(10, 99));
            await loading;

            Assert.Equal(new[] { 10u }, store.Lists[_Account].Select(g => g.Id));
            library.Shutdown();
        }

        [Fact]
        public async Task WithNothingFoundBeforeTheListWaitsForTheWholeCheck()
        {
            var steam = SteamOwning((10, "Alpha"));
            FakeOwnedGameStore store = new();
            var catalogue = PendingCatalogue();
            GameLibraryViewModel library = new(steam, _ => catalogue.Task, store, null);

            var loading = library.LoadAsync();

            Assert.Empty(library.Games);
            Assert.True(library.IsWaitingForGames);
            Assert.Equal("Downloading game list\u2026", library.Status);

            catalogue.SetResult(Entries(10, 20));
            await loading;

            Assert.False(library.IsWaitingForGames);
            Assert.Equal(new[] { 10u }, library.Games.Select(g => g.Id));
            Assert.Equal(new[] { 10u }, store.Lists[_Account].Select(g => g.Id));
            library.Shutdown();
        }

        [Fact]
        public async Task EachAccountStartsFromItsOwnGames()
        {
            var steam = SteamOwning((10, "Alpha"), (20, "Beta"));
            FakeOwnedGameStore store = new();
            store.Lists[_Account + 1] = Entries(20);
            var catalogue = PendingCatalogue();
            GameLibraryViewModel library = new(steam, _ => catalogue.Task, store, null);

            var loading = library.LoadAsync();
            Assert.Empty(library.Games);

            catalogue.SetResult(Entries(10, 20));
            await loading;

            Assert.Equal(new[] { 10u, 20u }, store.Lists[_Account].Select(g => g.Id).OrderBy(id => id));
            Assert.Equal(new[] { 20u }, store.Lists[_Account + 1].Select(g => g.Id));
            library.Shutdown();
        }

        /// <summary>
        /// A check cut short by Steam going away found only part of the library. Kept, it would start
        /// the next session with games missing until the full check caught up.
        /// </summary>
        [Fact]
        public async Task AListIsKeptOnlyWhenTheWholeCheckFinished()
        {
            var steam = SteamOwning((10, "Alpha"));
            FakeOwnedGameStore store = new();
            GameLibraryViewModel library = new(steam, _ => Task.FromResult(Entries(10, 20, 30)), store, null);
            steam.OwnershipQueried = appId =>
            {
                if (appId == 20)
                {
                    steam.SimulateDisconnect();
                }
            };

            await library.LoadAsync();

            Assert.Equal(0, store.SaveCount);
            Assert.False(store.Lists.ContainsKey(_Account));
            library.Shutdown();
        }

        [Fact]
        public async Task WhenTheGameListCannotBeDownloadedTheGamesSteamConfirmedStayShown()
        {
            var steam = SteamOwning((10, "Alpha"), (20, "Beta"));
            FakeOwnedGameStore store = new();
            store.Lists[_Account] = Entries(10, 20);
            GameLibraryViewModel library = new(
                steam,
                _ => Task.FromException<List<GameListEntry>>(new InvalidOperationException("offline")),
                store,
                null);
            List<string> errors = new();
            library.ErrorRaised += errors.Add;

            await library.LoadAsync();

            // Not replaced by the stand-in the picker shows when it has nothing at all.
            Assert.Equal(new[] { 10u, 20u }, library.Games.Select(g => g.Id));
            Assert.DoesNotContain(library.Games, g => g.Id == 480);
            Assert.Contains("may be missing", library.Status, StringComparison.Ordinal);
            Assert.Single(errors);
            Assert.Contains("offline", errors[0], StringComparison.Ordinal);

            // What was not checked against a new game list is not kept as if it had been.
            Assert.Equal(0, store.SaveCount);
            library.Shutdown();
        }

        /// <summary>
        /// Rebuilding the list when the full check found nothing new would throw away where the user
        /// had scrolled to while it ran.
        /// </summary>
        [Fact]
        public async Task WhenTheFullCheckFindsNothingNewTheListIsLeftAsItIs()
        {
            var steam = SteamOwning((10, "Alpha"), (20, "Beta"));
            FakeOwnedGameStore store = new();
            store.Lists[_Account] = Entries(10, 20);
            var catalogue = PendingCatalogue();
            GameLibraryViewModel library = new(steam, _ => catalogue.Task, store, null);

            var loading = library.LoadAsync();
            library.SelectedGame = library.Games[1];
            var changes = 0;
            void OnChanged(object sender, NotifyCollectionChangedEventArgs e) => changes++;
            library.Games.CollectionChanged += OnChanged;

            catalogue.SetResult(Entries(10, 20, 30));
            await loading;

            library.Games.CollectionChanged -= OnChanged;
            Assert.Equal(0, changes);
            Assert.Equal(20u, library.SelectedGame.Id);
            Assert.Equal("Showing 2 of 2 games.", library.Status);
            library.Shutdown();
        }

        [Fact]
        public async Task TheSlowerPathIsStillTakenWhenTheSavedListCannotBeRead()
        {
            var steam = SteamOwning((10, "Alpha"));
            GameLibraryViewModel library = new(steam, _ => Task.FromResult(Entries(10)), new ThrowingOwnedGameStore(), null);

            await library.LoadAsync();

            Assert.Equal(new[] { 10u }, library.Games.Select(g => g.Id));
            Assert.Equal("Showing 1 of 1 game.", library.Status);
            library.Shutdown();
        }

        /// <summary>A known list waits for no download: the catalogue is fetched while it is shown.</summary>
        [Fact]
        public async Task TheGameListIsDownloadedWhileTheKnownGamesAreRead()
        {
            var steam = SteamOwning((10, "Alpha"));
            FakeOwnedGameStore store = new();
            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            store.LoadGate = gate.Task;
            store.Lists[_Account] = Entries(10);
            var requested = 0;
            GameLibraryViewModel library = new(
                steam,
                _ =>
                {
                    Interlocked.Increment(ref requested);
                    return Task.FromResult(Entries(10));
                },
                store,
                null);

            var loading = library.LoadAsync();
            Assert.Equal(1, Volatile.Read(ref requested));

            gate.SetResult();
            await loading;
            Assert.Equal(new[] { 10u }, library.Games.Select(g => g.Id));
            library.Shutdown();
        }

        private sealed class ThrowingOwnedGameStore : IOwnedGameStore
        {
            public Task<List<GameListEntry>> LoadAsync(ulong steamId, CancellationToken cancellationToken) =>
                Task.FromException<List<GameListEntry>>(new System.IO.IOException("locked"));

            public Task SaveAsync(ulong steamId, IReadOnlyCollection<GameListEntry> games, CancellationToken cancellationToken) =>
                Task.FromException(new System.IO.IOException("locked"));
        }
    }
}
