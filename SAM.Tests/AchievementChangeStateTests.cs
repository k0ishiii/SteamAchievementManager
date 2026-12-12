using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Every changed achievement used to carry the same PENDING badge, and a tester could not tell
    /// what it meant: whether the change was saved, being saved, or refused. Each card now says
    /// where its change stands, and only Steam's confirmation takes the badge away. A badge that
    /// read as stored before Steam confirmed it would be the one thing this application must never
    /// do.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class AchievementChangeStateTests
    {
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        private static (FakeStats Steam, AchievementManagerViewModel Manager) Build(bool autoConfirmStore = false)
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = autoConfirmStore };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            steam.SeedAchievement("ACH_C", true, new DateTime(2024, 1, 1));

            AchievementManagerViewModel manager = new(steam, new FakeDialogService())
            {
                QueuedStoreDelayForTesting = TimeSpan.Zero,
                StoreConfirmationTimeoutForTesting = TimeSpan.FromHours(1),
            };
            manager.Load(Schema());
            return (steam, manager);
        }

        private static UserGameStatsSchema Schema() => new(
            new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha" },
                new() { Id = "ACH_B", Name = "Beta" },
                new() { Id = "ACH_C", Name = "Gamma" },
            },
            new List<StatDefinition>());

        private static AchievementViewModel Achievement(AchievementManagerViewModel manager, string id) =>
            manager.Achievements.Single(a => a.Id == id);

        private static void WaitForReloadRequest(AchievementManagerViewModel manager) =>
            Assert.True(
                SpinWait.SpinUntil(
                    () => manager.Status?.StartsWith("Retrieving stat information", StringComparison.Ordinal) == true,
                    _Wait),
                "The reload was never asked for.");

        [Fact]
        public void AChangeMadeHereSaysItIsNotStoredAndWhichWayItWillGo()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            var gamma = Achievement(manager, "ACH_C");

            alpha.IsUnlocked = true;
            gamma.IsUnlocked = false;

            Assert.Equal(AchievementChangeState.NotStored, alpha.ChangeState);
            Assert.Equal("NOT STORED", alpha.ChangeStateText);
            Assert.Equal(
                "Will be unlocked in Steam when you press Store changes. Until then nothing has changed in Steam.",
                alpha.ChangeStateDescription);
            Assert.Equal(
                "Will be locked in Steam when you press Store changes. Until then nothing has changed in Steam.",
                gamma.ChangeStateDescription);

            // Nothing has reached Steam.
            Assert.Empty(steam.AchievementWrites);
            Assert.Equal(0, steam.StoreCallCount);

            var beta = Achievement(manager, "ACH_B");
            Assert.Equal(AchievementChangeState.None, beta.ChangeState);
            Assert.Null(beta.ChangeStateText);
            Assert.Null(beta.ChangeStateDescription);
        }

        [Fact]
        public void PuttingAChangeBackBeforeStoringLeavesNothingToStore()
        {
            var (_, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");

            alpha.IsUnlocked = true;
            alpha.IsUnlocked = false;

            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
            Assert.Null(alpha.ChangeStateText);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public async Task ASentChangeIsStoringUntilSteamConfirmsItAndOnlyThenIsSettled()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;
            List<string> raised = new();
            alpha.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Equal(AchievementChangeState.Storing, alpha.ChangeState);
            Assert.Equal("STORING\u2026", alpha.ChangeStateText);
            Assert.Equal("Sent to Steam. Waiting for Steam to confirm that it kept the change.", alpha.ChangeStateDescription);
            Assert.False(alpha.IsAchieved);
            Assert.Contains(nameof(AchievementViewModel.ChangeStateText), raised);
            Assert.Equal(AchievementChangeState.None, Achievement(manager, "ACH_B").ChangeState);

            raised.Clear();
            steam.RaiseStatsStored(1);

            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
            Assert.Null(alpha.ChangeStateText);
            Assert.True(alpha.IsAchieved);
            Assert.Contains(nameof(AchievementViewModel.ChangeStateText), raised);
        }

        /// <summary>
        /// Steam refuses a store with one verdict for all of it. Every achievement it carried keeps its
        /// change, says the store failed, and keeps saying so through the reload that follows, until
        /// the user stores again or puts the change back.
        /// </summary>
        [Fact]
        public async Task AStoreSteamRefusesIsShownAsFailedUntilTheUserActsOnIt()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            var beta = Achievement(manager, "ACH_B");
            alpha.IsUnlocked = true;
            beta.IsUnlocked = true;
            List<string> errors = new();
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);
            steam.RaiseStatsStored(8);

            Assert.Equal(AchievementChangeState.StoreFailed, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.StoreFailed, beta.ChangeState);
            Assert.Equal("STORE FAILED", alpha.ChangeStateText);
            Assert.Contains("refused", alpha.ChangeStateDescription, StringComparison.Ordinal);
            Assert.True(alpha.IsModified);
            Assert.False(alpha.IsAchieved);
            Assert.Single(errors);

            // Steam put its own values back; the reload reads them, and the refusal stays shown.
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            manager.Load(Schema());
            Assert.Equal(AchievementChangeState.StoreFailed, alpha.ChangeState);

            // Putting one change back ends it; making it again is a new change, not a failed one.
            beta.IsUnlocked = false;
            Assert.Equal(AchievementChangeState.None, beta.ChangeState);
            beta.IsUnlocked = true;
            Assert.Equal(AchievementChangeState.NotStored, beta.ChangeState);

            // Storing again tries afresh.
            await manager.StoreCommand.ExecuteAsync(null);
            Assert.Equal(AchievementChangeState.Storing, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.Storing, beta.ChangeState);
            steam.RaiseStatsStored(1);
            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.None, beta.ChangeState);
            Assert.True(alpha.IsAchieved);
        }

        /// <summary>
        /// Steam never answering leaves it unknown whether the change was kept. The card says exactly
        /// that, not stored and not failed, until the reload that follows reads Steam again.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AStoreSteamNeverAnswersIsUnconfirmedUntilSteamIsReadAgain(bool steamKeptIt)
        {
            var (steam, manager) = Build();
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromMilliseconds(50);
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;
            ConcurrentQueue<string> errors = new();
            manager.ErrorRaised += errors.Enqueue;

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.Equal(AchievementChangeState.Storing, alpha.ChangeState);

            WaitForReloadRequest(manager);
            Assert.Contains(errors, e => e.Contains("did not confirm", StringComparison.Ordinal));
            Assert.Equal(AchievementChangeState.Unconfirmed, alpha.ChangeState);
            Assert.Equal("UNCONFIRMED", alpha.ChangeStateText);
            Assert.Contains("may or may not have been stored", alpha.ChangeStateDescription, StringComparison.Ordinal);

            // The reload answers with what Steam holds.
            steam.SeedAchievement("ACH_A", steamKeptIt);
            manager.Load(Schema());

            Assert.Equal(steamKeptIt, alpha.IsAchieved);
            Assert.Equal(
                steamKeptIt == true ? AchievementChangeState.None : AchievementChangeState.NotStored,
                alpha.ChangeState);
        }

        /// <summary>A verdict that turns up after the store was given up on settles nothing.</summary>
        [Fact]
        public async Task AVerdictThatArrivesAfterTheStoreWasGivenUpOnDoesNotMarkItStored()
        {
            var (steam, manager) = Build();
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromMilliseconds(50);
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;

            await manager.StoreCommand.ExecuteAsync(null);
            WaitForReloadRequest(manager);

            steam.RaiseStatsStored(1);

            Assert.Equal(AchievementChangeState.Unconfirmed, alpha.ChangeState);
            Assert.False(alpha.IsAchieved);
        }

        [Fact]
        public async Task ADisconnectWhileStoringLeavesTheChangeUnconfirmed()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;
            List<string> errors = new();
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);
            steam.SimulateDisconnect();

            Assert.Equal(AchievementChangeState.Unconfirmed, alpha.ChangeState);
            Assert.Contains(errors, e => e.Contains("may not have been saved", StringComparison.Ordinal));
            Assert.False(alpha.IsAchieved);
        }

        /// <summary>
        /// An edit made while a store is on its way was not part of it. The card shows the store until
        /// Steam answers; then the new edit is what is left to store.
        /// </summary>
        [Fact]
        public async Task AnEditMadeWhileStoringIsKeptForTheNextStore()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);

            alpha.IsUnlocked = false;
            Assert.Equal(AchievementChangeState.Storing, alpha.ChangeState);

            steam.RaiseStatsStored(1);

            Assert.True(alpha.IsAchieved);
            Assert.False(alpha.IsUnlocked);
            Assert.Equal(AchievementChangeState.NotStored, alpha.ChangeState);
            Assert.Equal(
                "Will be locked in Steam when you press Store changes. Until then nothing has changed in Steam.",
                alpha.ChangeStateDescription);
        }

        [Fact]
        public async Task ConsecutiveStoresEachSettleOnlyWhatTheyCarried()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            var beta = Achievement(manager, "ACH_B");

            alpha.IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            steam.RaiseStatsStored(1);
            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);

            beta.IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.Storing, beta.ChangeState);

            steam.RaiseStatsStored(1);
            Assert.Equal(AchievementChangeState.None, beta.ChangeState);
            Assert.True(beta.IsAchieved);
        }

        /// <summary>A reload that answers while a store waits is held back; the card goes on showing the store.</summary>
        [Fact]
        public async Task AReloadArrivingWhileStoringDoesNotSettleTheStore()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);

            steam.RaiseStatsReceived(1);
            Assert.Equal(AchievementChangeState.Storing, alpha.ChangeState);

            steam.RaiseStatsStored(1);
            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
        }

        /// <summary>
        /// A store Steam would not even take is reported, and its changes are put back as they were
        /// (the existing behaviour): nothing is left looking as if it were on its way.
        /// </summary>
        [Fact]
        public async Task AStoreSteamWouldNotTakeLeavesNothingShownAsStoring()
        {
            var (steam, manager) = Build();
            steam.StoreSucceeds = false;
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;

            List<string> errors = new();
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Equal(new[] { "An error occurred while storing, aborting." }, errors);
            Assert.False(alpha.IsModified);
            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
            Assert.False(manager.IsBusy);
        }

        [Fact]
        public async Task AQueuedStoreMarksEachAchievementAsItIsSentAndSettlesItWhenConfirmed()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            var beta = Achievement(manager, "ACH_B");
            alpha.IsUnlocked = true;
            beta.IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Equal(1, steam.StoreCallCount);
            Assert.Equal(AchievementChangeState.Storing, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.NotStored, beta.ChangeState);

            steam.RaiseStatsStored(1);
            Assert.True(SpinWait.SpinUntil(() => steam.StoreCallCount == 2, _Wait), "The second item was never sent.");
            Assert.Equal(AchievementChangeState.None, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.Storing, beta.ChangeState);

            steam.RaiseStatsStored(1);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(_Wait)));
            Assert.Equal(AchievementChangeState.None, beta.ChangeState);
            Assert.True(beta.IsAchieved);
        }

        [Fact]
        public async Task AQueuedItemSteamRefusesIsShownAsFailedAndTheRestAreStillNotStored()
        {
            var (steam, manager) = Build();
            var alpha = Achievement(manager, "ACH_A");
            var beta = Achievement(manager, "ACH_B");
            alpha.IsUnlocked = true;
            beta.IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            steam.RaiseStatsStored(8);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(_Wait)));

            Assert.Equal(1, steam.StoreCallCount);
            Assert.Equal(AchievementChangeState.StoreFailed, alpha.ChangeState);
            Assert.Equal(AchievementChangeState.NotStored, beta.ChangeState);
        }

        /// <summary>
        /// The tester read "Unlocked by: 35.4%" as something about their own account. It is the share
        /// of all the game's players who have the achievement, and now says so.
        /// </summary>
        [Theory]
        [InlineData(35.4, "35.4% of players")]
        [InlineData(100.0, "100.0% of players")]
        [InlineData(5.0, "5.0% of players")]
        [InlineData(1.4, "Rare: 1.4% of players")]
        [InlineData(0.04, "Rare: 0.0% of players")]
        public void RarityIsDescribedAsAShareOfAllPlayers(double percentage, string expected)
        {
            using CultureScope culture = new("it-IT");
            AchievementViewModel achievement = new(
                480,
                new AchievementDefinition { Id = "ACH", Name = "Name" },
                false,
                null);

            achievement.RarityPercentage = percentage;

            Assert.Equal(expected, achievement.RarityText);
        }
    }
}
