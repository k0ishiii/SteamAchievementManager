using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Settings;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// A tester asked for a way to take games they do not want to see off the picker's list. Hiding
    /// is a choice about this list on this computer: it must take effect at once, be undone as easily,
    /// and never be confused with anything done to the game or the account in Steam.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class GameLibraryHiddenGamesTests
    {
        private static async Task<GameLibraryViewModel> LoadedLibrary(FakeLibrary steam, HiddenGameList hidden = null)
        {
            var ids = new List<GameListEntry> { new(10, "normal"), new(20, "normal"), new(30, "normal") };
            GameLibraryViewModel library = new(steam, _ => Task.FromResult(ids), null, hidden);
            await library.LoadAsync();
            return library;
        }

        private static FakeLibrary SteamOwningThreeGames()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Alpha");
            steam.Add(20, "Beta");
            steam.Add(30, "Gamma");
            return steam;
        }

        private static GameViewModel Game(GameLibraryViewModel library, uint id) => library.Games.Single(g => g.Id == id);

        [Fact]
        public async Task AHiddenGameLeavesTheListAtOnceAndTheNextGameIsSelected()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            library.SelectedGame = Game(library, 20);
            List<GameViewModel> hidden = new();
            library.GameHidden += hidden.Add;

            library.HideGameCommand.Execute(null);

            Assert.Equal(new[] { 10u, 30u }, library.Games.Select(g => g.Id));
            Assert.Equal(30u, library.SelectedGame.Id);
            Assert.Equal(new[] { 20u }, hidden.Select(g => g.Id));
            Assert.Equal(3, library.TotalCount);
            Assert.Equal(1, library.HiddenCount);
            Assert.True(library.HasHiddenGames);
            Assert.Equal("Hidden games (1)", library.HiddenGamesLabel);
            Assert.Equal("Showing 2 of 3 games (1 hidden).", library.Status);
            library.Shutdown();
        }

        [Fact]
        public async Task HidingTheLastGameInTheListSelectsTheOneBeforeIt()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            library.SelectedGame = Game(library, 30);

            library.HideGameCommand.Execute(null);

            Assert.Equal(20u, library.SelectedGame.Id);
            library.Shutdown();
        }

        /// <summary>The context menu hides the game it was opened on, which need not be the selected one.</summary>
        [Fact]
        public async Task TheGameNamedByTheCommandIsHiddenRatherThanTheSelectedOne()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            library.SelectedGame = Game(library, 10);

            library.HideGameCommand.Execute(Game(library, 30));

            Assert.Equal(new[] { 10u, 20u }, library.Games.Select(g => g.Id));
            Assert.Equal(10u, library.SelectedGame.Id);
            library.Shutdown();
        }

        [Fact]
        public async Task SeveralGamesCanBeHiddenAndHidingOneTwiceChangesNothing()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            var alpha = Game(library, 10);
            var gamma = Game(library, 30);
            var announced = 0;
            library.GameHidden += _ => announced++;

            library.HideGame(alpha);
            library.HideGame(gamma);
            library.HideGame(alpha);

            Assert.Equal(new[] { 20u }, library.Games.Select(g => g.Id));
            Assert.Equal(2, library.HiddenListCount);
            Assert.Equal(2, announced);
            library.Shutdown();
        }

        [Fact]
        public async Task NothingCanBeHiddenWithNoGameSelected()
        {
            FakeLibrary steam = new();
            GameLibraryViewModel library = new(steam, _ => Task.FromResult(new List<GameListEntry>()));
            await library.LoadAsync();

            Assert.Null(library.SelectedGame);
            Assert.False(library.HideGameCommand.CanExecute(null));
            library.HideGame(null);
            Assert.False(library.HasHiddenGames);
            library.Shutdown();
        }

        /// <summary>Hiding changes only this list, so it does not need Steam to be there.</summary>
        [Fact]
        public async Task AGameCanBeHiddenWhileSteamIsAway()
        {
            var steam = SteamOwningThreeGames();
            var library = await LoadedLibrary(steam);
            library.SelectedGame = Game(library, 10);
            steam.SimulateDisconnect();

            Assert.True(library.HideGameCommand.CanExecute(null));
            library.HideGameCommand.Execute(null);

            Assert.DoesNotContain(library.Games, g => g.Id == 10);
            library.Shutdown();
        }

        [Fact]
        public async Task AHiddenGameComesBackWhenShownAgainAndShowingAllBringsEveryOneBack()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            library.HideGame(Game(library, 10));
            library.HideGame(Game(library, 20));

            Assert.True(library.RestoreGame(10));
            Assert.False(library.RestoreGame(10));
            Assert.Equal(new[] { 10u, 30u }, library.Games.Select(g => g.Id));

            Assert.Equal(1, library.RestoreAllGames());
            Assert.Equal(0, library.RestoreAllGames());

            Assert.Equal(new[] { 10u, 20u, 30u }, library.Games.Select(g => g.Id));
            Assert.False(library.HasHiddenGames);
            Assert.Equal("Hidden games (0)", library.HiddenGamesLabel);
            Assert.Equal("Showing 3 of 3 games.", library.Status);
            library.Shutdown();
        }

        [Fact]
        public async Task AHiddenGameStaysHiddenWhenTheListIsRefreshed()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            library.HideGame(Game(library, 20));

            await library.LoadAsync();

            Assert.Equal(new[] { 10u, 30u }, library.Games.Select(g => g.Id));
            Assert.Equal("Showing 2 of 3 games (1 hidden).", library.Status);
            library.Shutdown();
        }

        /// <summary>
        /// An empty list used to blame the search or the category filters. With games hidden by the
        /// user, neither brings them back, so the message must name the place that does.
        /// </summary>
        [Fact]
        public async Task AnEmptyListSaysTheGamesWereHiddenAndWhereToShowThemAgain()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Alpha");
            GameLibraryViewModel library = new(steam, _ => Task.FromResult(new List<GameListEntry> { new(10, "normal") }));
            await library.LoadAsync();

            library.HideGame(Game(library, 10));
            Assert.Equal("You hid your only game. Open Hidden games to show it again.", library.EmptyDetail);

            library.SearchText = "Alp";
            Assert.Equal("1 game matches \u201CAlp\u201D, but you hid it. Open Hidden games to show it again.", library.EmptyDetail);
            library.Shutdown();

            var three = await LoadedLibrary(SteamOwningThreeGames());
            foreach (var game in three.Games.ToList())
            {
                three.HideGame(game);
            }

            Assert.Equal("You hid all 3 of your games. Open Hidden games to show them again.", three.EmptyDetail);
            three.SearchText = "a";
            Assert.Equal("3 games match \u201Ca\u201D, but you hid them. Open Hidden games to show them again.", three.EmptyDetail);
            three.Shutdown();
        }

        [Fact]
        public async Task AHiddenGameIsNotBroughtBackByTypingItsAppId()
        {
            var library = await LoadedLibrary(SteamOwningThreeGames());
            library.HideGame(Game(library, 20));
            List<string> errors = new();
            library.ErrorRaised += errors.Add;

            library.AddGameById("20");

            Assert.Equal(new[] { "You hid that game from the Picker. Open Hidden games to show it again." }, errors);
            Assert.Equal(new[] { 10u, 30u }, library.Games.Select(g => g.Id));
            library.Shutdown();
        }

        /// <summary>
        /// A game hidden under another account, or refunded since, is not in this account's list; the
        /// dialog still has to name it, so it can be shown again.
        /// </summary>
        [Fact]
        public async Task HiddenGamesAreListedByNameEvenWhenThisAccountDoesNotOwnThem()
        {
            var steam = SteamOwningThreeGames();
            steam.Add(555, "Zeta Demo");
            steam.Remove(555);
            HiddenGameList hidden = new();
            hidden.Hide(555);
            hidden.Hide(777);
            var library = await LoadedLibrary(steam, hidden);
            library.HideGame(Game(library, 10));

            var listed = library.GetHiddenGames();

            Assert.Equal(new[] { "Alpha", "App 777", "Zeta Demo" }, listed.Select(g => g.Name));
            Assert.Equal(new[] { 10u, 777u, 555u }, listed.Select(g => g.AppId));
            Assert.Equal(1, library.HiddenCount);
            Assert.Equal(3, library.HiddenListCount);
            Assert.Equal("Showing 2 of 3 games (1 hidden).", library.Status);
            library.Shutdown();
        }
    }

    /// <summary>The dialog that lists the hidden games and shows them again.</summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class HiddenGamesViewModelTests
    {
        private static async Task<GameLibraryViewModel> LibraryWithHidden(params uint[] hiddenIds)
        {
            FakeLibrary steam = new();
            steam.Add(10, "Alpha");
            steam.Add(20, "Beta");
            steam.Add(30, "Gamma");
            HiddenGameList hidden = new();
            foreach (var id in hiddenIds)
            {
                hidden.Hide(id);
            }

            GameLibraryViewModel library = new(
                steam,
                _ => Task.FromResult(new List<GameListEntry> { new(10, "normal"), new(20, "normal"), new(30, "normal") }),
                null,
                hidden);
            await library.LoadAsync();
            return library;
        }

        [Fact]
        public async Task TheSummarySaysHowManyGamesAreHiddenAndThatSteamIsNotChanged()
        {
            var none = new HiddenGamesViewModel(await LibraryWithHidden());
            var one = new HiddenGamesViewModel(await LibraryWithHidden(20));
            var two = new HiddenGamesViewModel(await LibraryWithHidden(10, 30));

            Assert.True(none.IsEmpty);
            Assert.Equal("To hide a game, right-click it in the Picker, or select it and press Delete.", none.Summary);
            Assert.False(none.RestoreAllCommand.CanExecute(null));

            Assert.Equal("1 game is hidden from the Picker. Hiding a game changes nothing in Steam.", one.Summary);
            Assert.Equal("2 games are hidden from the Picker. Hiding a game changes nothing in Steam.", two.Summary);
            Assert.Equal(new[] { "Alpha", "Gamma" }, two.Games.Select(g => g.Name));
            Assert.Equal("Unhide Alpha", two.Games[0].RestoreName);
            Assert.Equal("10", two.Games[0].IdText);
        }

        [Fact]
        public async Task ShowingOneGameAgainPutsItBackInThePickerAndTakesItOffTheDialog()
        {
            var library = await LibraryWithHidden(10, 30);
            HiddenGamesViewModel dialog = new(library);
            List<string> changed = new();
            dialog.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            dialog.RestoreCommand.Execute(dialog.Games[0]);

            Assert.Equal(new[] { "Gamma" }, dialog.Games.Select(g => g.Name));
            Assert.Contains(10u, library.Games.Select(g => g.Id));
            Assert.Contains(nameof(HiddenGamesViewModel.Summary), changed);

            dialog.RestoreCommand.Execute(dialog.Games[0]);

            Assert.True(dialog.IsEmpty);
            Assert.False(dialog.RestoreAllCommand.CanExecute(null));
            Assert.Equal(3, library.DisplayedCount);
            Assert.False(dialog.RestoreCommand.CanExecute(null));
        }

        [Fact]
        public async Task ShowingEveryGameAgainAsksFirstAndANoChangesNothing()
        {
            var library = await LibraryWithHidden(10, 20, 30);
            HiddenGamesViewModel dialog = new(library);
            List<int> asked = new();
            var answer = false;
            dialog.ConfirmRestoreAll = count =>
            {
                asked.Add(count);
                return answer;
            };

            dialog.RestoreAllCommand.Execute(null);

            Assert.Equal(new[] { 3 }, asked);
            Assert.Equal(3, dialog.Games.Count);
            Assert.Equal(0, library.DisplayedCount);

            answer = true;
            dialog.RestoreAllCommand.Execute(null);

            Assert.True(dialog.IsEmpty);
            Assert.Equal(3, library.DisplayedCount);
            Assert.False(library.HasHiddenGames);
        }
    }

    /// <summary>
    /// Hidden games kept on disk, through the picker's view model: what the user hides in one
    /// session is still hidden in the next, and a save that fails says so instead of losing the
    /// choice quietly.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class GameLibraryHiddenGamesPersistenceTests
    {
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        private static FakeLibrary SteamOwningThreeGames()
        {
            FakeLibrary steam = new();
            steam.Add(10, "Alpha");
            steam.Add(20, "Beta");
            steam.Add(30, "Gamma");
            return steam;
        }

        private static GameLibraryViewModel Library(FakeLibrary steam, HiddenGameList hidden) => new(
            steam,
            _ => Task.FromResult(new List<GameListEntry> { new(10, "normal"), new(20, "normal"), new(30, "normal") }),
            null,
            hidden);

        [Fact]
        public async Task GamesHiddenInOneSessionAreStillHiddenInTheNext()
        {
            using TemporaryFolder folder = new();
            var first = Library(SteamOwningThreeGames(), HiddenGameList.LoadFrom(new[] { folder.Path }));
            await first.LoadAsync();
            first.HideGame(first.Games.Single(g => g.Id == 20));
            Assert.True(first.WaitForPendingSaves(_Wait));
            first.Shutdown();

            var second = Library(SteamOwningThreeGames(), HiddenGameList.LoadFrom(new[] { folder.Path }));
            await second.LoadAsync();

            Assert.Equal(new[] { 10u, 30u }, second.Games.Select(g => g.Id));
            Assert.Null(second.HiddenGamesProblem);

            Assert.True(second.RestoreGame(20));
            Assert.True(second.WaitForPendingSaves(_Wait));
            second.Shutdown();

            Assert.Empty(HiddenGameList.LoadFrom(new[] { folder.Path }).AppIds);
        }

        [Fact]
        public async Task ASaveThatFailsSaysTheChoiceLastsOnlyUntilSamCloses()
        {
            using TemporaryFolder folder = new();
            var notAFolder = Path.Combine(folder.Path, "file");
            File.WriteAllText(notAFolder, "in the way");
            var library = Library(SteamOwningThreeGames(), HiddenGameList.LoadFrom(new[] { notAFolder }));
            await library.LoadAsync();
            List<string> warnings = new();
            library.WarningRaised += message =>
            {
                lock (warnings)
                {
                    warnings.Add(message);
                }
            };

            library.HideGame(library.Games.Single(g => g.Id == 20));

            Assert.True(SpinWait.SpinUntil(
                () =>
                {
                    lock (warnings)
                    {
                        return warnings.Count > 0;
                    }
                },
                _Wait));
            Assert.Equal("Could not save the list of hidden games, so this change lasts only until SAM closes.", warnings.Single());

            // Still hidden for the rest of the session.
            Assert.DoesNotContain(library.Games, g => g.Id == 20);
            library.Shutdown();
        }

        /// <summary>
        /// A list another program held open while the picker started is read again before the first
        /// save. The games in it are hidden once more instead of being lost to the new list.
        /// </summary>
        [Fact]
        public async Task AListThatCouldNotBeOpenedAtStartIsKeptAndItsGamesHiddenAgain()
        {
            using TemporaryFolder folder = new();
            var path = Path.Combine(folder.Path, HiddenGameList.FileName);
            File.WriteAllBytes(path, HiddenGameList.Serialize(new uint[] { 10 }));

            HiddenGameList hidden;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                hidden = HiddenGameList.LoadFrom(new[] { folder.Path });
            }

            var library = Library(SteamOwningThreeGames(), hidden);
            await library.LoadAsync();
            Assert.Contains("could not be opened", library.HiddenGamesProblem, StringComparison.Ordinal);
            Assert.Equal(3, library.DisplayedCount);

            library.HideGame(library.Games.Single(g => g.Id == 20));

            Assert.True(SpinWait.SpinUntil(() => library.DisplayedCount == 1, _Wait));
            Assert.Equal(new[] { 30u }, library.Games.Select(g => g.Id));
            Assert.Equal(new[] { 10u, 20u }, HiddenGameList.LoadFrom(new[] { folder.Path }).AppIds);
            library.Shutdown();
        }
    }
}
