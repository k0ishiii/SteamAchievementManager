using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SAM.Core.Snapshots;
using SAM.Core.Steam;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class AchievementManagerViewModelTests
    {
        private static UserGameStatsSchema BuildSchema(FakeStats steam)
        {
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", true, new DateTime(2024, 1, 1));
            steam.SeedAchievement("ACH_C", false);
            steam.SeedInt("kills", 7);

            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 0 },
                new() { Id = "ACH_B", Name = "Beta", Description = "second", Permission = 0 },
                new() { Id = "ACH_C", Name = "Gamma", Description = "third", Permission = 1 },
            };
            var stats = new List<StatDefinition>
            {
                new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 100 },
            };
            return new UserGameStatsSchema(definitions, stats);
        }

        /// <summary>
        /// Three unprotected, initially-locked achievements plus one stat -- unlike
        /// <see cref="BuildSchema"/>, every achievement here can actually be staged unlocked,
        /// which the queued-store tests need for more than one achievement at a time.
        /// </summary>
        private static UserGameStatsSchema BuildQueueableSchema(FakeStats steam)
        {
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            steam.SeedAchievement("ACH_C", false);
            steam.SeedInt("kills", 7);

            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 0 },
                new() { Id = "ACH_B", Name = "Beta", Description = "second", Permission = 0 },
                new() { Id = "ACH_C", Name = "Gamma", Description = "third", Permission = 0 },
            };
            var stats = new List<StatDefinition>
            {
                new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 100 },
            };
            return new UserGameStatsSchema(definitions, stats);
        }

        [Fact]
        public void MissingSchemaFailsGracefullyWithoutThrowing()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());

            manager.BeginLoad();
            steam.RaiseStatsReceived(1);

            Assert.False(manager.IsBusy);
        }

        [Fact]
        public void LoadBuildsAchievementsAndStatisticsWithCorrectTotals()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            Assert.Equal(3, manager.AchievementCount);
            Assert.Equal(1, manager.StatisticCount);
            Assert.Equal(1, manager.UnlockedCount);
            Assert.Equal(100.0 / 3.0, manager.CompletionPercentage, 3);
            Assert.Equal("1 of 3 unlocked", manager.CompletionText);
            Assert.False(manager.IsModified);
            Assert.False(manager.StoreCommand.CanExecute(null));
        }

        [Fact]
        public void StatusReportsHowManyOfTheLoadedAchievementsAreCurrentlyShown()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            Assert.Equal("Showing 3 of 3 achievements.", manager.Status);

            manager.SearchText = "alph";
            Assert.Equal("Showing 1 of 3 achievements.", manager.Status);

            manager.SearchText = "";
            manager.Filter = AchievementFilter.Unlocked;
            Assert.Equal("Showing 1 of 3 achievements.", manager.Status);

            manager.SearchText = "nothing matches this";
            Assert.Equal("Showing 0 of 3 achievements.", manager.Status);
        }

        [Fact]
        public void StatusReportsNoAchievementsFoundForAnEmptySchema()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(Enumerable.Empty<AchievementDefinition>(), Enumerable.Empty<StatDefinition>()));

            Assert.Equal("No achievements found.", manager.Status);

            manager.IsStatisticsTabSelected = true;
            Assert.Equal("No statistics found.", manager.Status);
        }

        /// <summary>
        /// Both tabs share one search, so on the statistics tab the footer used to count the
        /// matching achievements: "Showing 5 of 5 achievements." under a list of six statistics.
        /// </summary>
        [Fact]
        public void StatusCountsTheStatisticsWhileTheirTabIsTheOneShown()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.IsStatisticsTabSelected = true;
            Assert.Equal("Showing 1 of 1 statistic.", manager.Status);

            manager.SearchText = "alph";
            Assert.Equal("Showing 0 of 1 statistic.", manager.Status);

            manager.IsStatisticsTabSelected = false;
            Assert.Equal("Showing 1 of 3 achievements.", manager.Status);
        }

        [Fact]
        public void TheOfflineMessageOutranksTheCountOnEitherTab()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            steam.SimulateDisconnect();
            manager.IsStatisticsTabSelected = true;

            Assert.Equal(manager.DisconnectedMessage, manager.Status);
        }

        [Fact]
        public void DisconnectingOutranksTheSearchStatusEvenAfterAFilterChange()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            steam.SimulateDisconnect();
            Assert.Equal(manager.DisconnectedMessage, manager.Status);

            // Filtering after a disconnect must not silently paper back over the banner-
            // adjacent message with a count as if nothing were wrong.
            manager.SearchText = "alph";
            Assert.Equal(manager.DisconnectedMessage, manager.Status);
        }

        [Fact]
        public void FilterAndSearchNarrowTheAchievementList()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.Filter = AchievementFilter.Locked;
            Assert.Equal(2, manager.Achievements.Count);

            manager.Filter = AchievementFilter.Unlocked;
            Assert.Single(manager.Achievements);
            Assert.Equal("ACH_B", manager.Achievements[0].Id);

            manager.Filter = AchievementFilter.All;
            manager.SearchText = "alph";
            Assert.Single(manager.Achievements);
            Assert.Equal("ACH_A", manager.Achievements[0].Id);
        }

        [Fact]
        public void BulkCommandsSkipProtectedAchievements()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam)); // ACH_C is permission 1 (protected)

            manager.UnlockAllCommand.Execute(null);
            Assert.Equal(2, manager.UnlockedCount);
            Assert.Equal(1, manager.ModifiedAchievementCount);
            Assert.True(manager.StoreCommand.CanExecute(null));

            manager.LockAllCommand.Execute(null);
            Assert.Equal(0, manager.UnlockedCount);

            manager.InvertAllCommand.Execute(null);
            Assert.Equal(2, manager.UnlockedCount);
        }

        [Fact]
        public async Task StoreCommitsOnlyGenuinelyChangedEntriesAndReportsWhatItDid()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Statistics[0].ValueText = "55";

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Equal(1, steam.StoreCallCount);
            Assert.Equal(new[] { "ACH_A" }, steam.StoredAchievements);
            Assert.Equal(new[] { "kills" }, steam.StoredStats);
            Assert.Single(infos);
            Assert.Equal("Stored 1 achievement and 1 statistic.", infos[0]);
            Assert.False(manager.IsModified);
        }

        /// <summary>
        /// The store message used to read "Stored 1 achievements and 0 statistics." for the
        /// commonest store there is.
        /// </summary>
        [Theory]
        [InlineData(1, 0, "1 achievement")]
        [InlineData(2, 0, "2 achievements")]
        [InlineData(0, 1, "1 statistic")]
        [InlineData(0, 3, "3 statistics")]
        [InlineData(1, 1, "1 achievement and 1 statistic")]
        [InlineData(2, 3, "2 achievements and 3 statistics")]
        [InlineData(0, 0, "0 achievements")]
        public void CountsAreDescribedInTheRightNumberWithoutEmptyKinds(int achievements, int statistics, string expected)
        {
            Assert.Equal(expected, AchievementManagerViewModel.DescribeCounts(achievements, statistics));
        }

        [Fact]
        public async Task FailedStoreIsReportedAndRevertsPendingState()
        {
            FakeStats failing = new() { InstallPath = null, SetAchievementSucceeds = false };
            failing.SeedAchievement("ACH_X", false);
            AchievementManagerViewModel manager = new(failing, new FakeDialogService());
            var failures = new List<string>();
            manager.ErrorRaised += failures.Add;
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition> { new() { Id = "ACH_X", Name = "X", Description = "", Permission = 0 } },
                new List<StatDefinition>()));

            manager.Achievements[0].IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Single(failures);
            Assert.Contains("ACH_X", failures[0]);
            Assert.False(manager.IsModified);
            Assert.Equal(0, failing.StoreCallCount);
        }

        [Fact]
        public async Task ResetAsksThreeQuestionsInOrderAndAppliesTheAnswers()
        {
            FakeStats steam = new() { InstallPath = null };
            FakeDialogService dialogs = new();
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(true);

            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(new UserGameStatsSchema(Enumerable.Empty<AchievementDefinition>(), Enumerable.Empty<StatDefinition>()));

            await manager.ResetAllCommand.ExecuteAsync(null);

            Assert.Equal(3, dialogs.Calls.Count);
            Assert.Equal(DialogSeverity.Warning, dialogs.Calls[0].Severity);
            Assert.Equal(DialogSeverity.Question, dialogs.Calls[1].Severity);
            Assert.Equal(DialogSeverity.Error, dialogs.Calls[2].Severity);
            Assert.Equal(1, steam.ResetCallCount);
            Assert.True(steam.LastResetIncludedAchievements);
        }

        [Fact]
        public async Task DecliningTheFirstResetQuestionStopsTheFlowImmediately()
        {
            FakeStats steam = new() { InstallPath = null };
            FakeDialogService dialogs = new();
            dialogs.Answers.Enqueue(false);

            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(new UserGameStatsSchema(Enumerable.Empty<AchievementDefinition>(), Enumerable.Empty<StatDefinition>()));

            await manager.ResetAllCommand.ExecuteAsync(null);

            Assert.Single(dialogs.Calls);
            Assert.Equal(0, steam.ResetCallCount);
        }

        [Fact]
        public async Task DecliningTheFinalResetQuestionAbortsAfterAskingAllThree()
        {
            FakeStats steam = new() { InstallPath = null };
            FakeDialogService dialogs = new();
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(false);
            dialogs.Answers.Enqueue(false);

            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(new UserGameStatsSchema(Enumerable.Empty<AchievementDefinition>(), Enumerable.Empty<StatDefinition>()));

            await manager.ResetAllCommand.ExecuteAsync(null);

            Assert.Equal(3, dialogs.Calls.Count);
            Assert.Equal(0, steam.ResetCallCount);
        }

        [Fact]
        public void UnsolicitedReloadPreservesAPendingAchievementUnlock()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            var schema = BuildSchema(steam);
            manager.Load(schema);

            // The user stages an unlock, then Steam redelivers stats on its own -- another
            // app's request landing on the shared pipe, say -- reloading before the user
            // ever gets to store.
            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            Assert.True(manager.IsModified);

            manager.Load(schema);

            Assert.True(manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked);
            Assert.True(manager.IsModified);
        }

        [Fact]
        public void ReloadDoesNotForceAPendingEditOntoAnAchievementNowProtected()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 0 },
            };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(definitions, Enumerable.Empty<StatDefinition>()));

            manager.Achievements[0].IsUnlocked = true;
            Assert.True(manager.IsModified);

            // The reloaded schema now marks the same achievement protected -- the pending
            // unlock must be dropped, not forced through as it would be for a fresh edit.
            var reprotected = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 1 },
            };
            manager.Load(new UserGameStatsSchema(reprotected, Enumerable.Empty<StatDefinition>()));

            Assert.False(manager.Achievements[0].IsUnlocked);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public void UnsolicitedReloadPreservesAPendingStatisticEdit()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            var schema = BuildSchema(steam);
            manager.Load(schema);

            manager.Statistics[0].ValueText = "55";
            Assert.True(manager.IsModified);

            manager.Load(schema);

            Assert.Equal("55", manager.Statistics[0].ValueText);
            Assert.True(manager.IsModified);
        }

        [Fact]
        public void ReloadWithAnUnchangedIdReusesTheSameAchievementAndStatisticInstances()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            var schema = BuildSchema(steam);
            manager.Load(schema);

            var achievementBefore = manager.Achievements.First(a => a.Id == "ACH_A");
            var statisticBefore = manager.Statistics[0];

            manager.Load(schema);

            var achievementAfter = manager.Achievements.First(a => a.Id == "ACH_A");
            var statisticAfter = manager.Statistics[0];

            // The actual point of M-05: a reload with nothing new updates the existing
            // instances in place rather than replacing every one of them.
            Assert.Same(achievementBefore, achievementAfter);
            Assert.Same(statisticBefore, statisticAfter);
        }

        [Fact]
        public void ReloadWithChangedDisplayTextUpdatesTheReusedInstanceInPlace()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            var original = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Original Name", Description = "Original description", Permission = 0 },
            };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(original, Enumerable.Empty<StatDefinition>()));

            var before = manager.Achievements[0];
            Assert.Equal("Original Name", before.Name);

            // A redelivered schema can legitimately carry different display text -- a
            // language change, say -- and a reused instance must not go on showing what it
            // was first constructed with.
            var retranslated = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Translated Name", Description = "Translated description", Permission = 0 },
            };
            manager.Load(new UserGameStatsSchema(retranslated, Enumerable.Empty<StatDefinition>()));

            var after = manager.Achievements[0];
            Assert.Same(before, after);
            Assert.Equal("Translated Name", after.Name);
            Assert.Equal("Translated description", after.Description);
        }

        [Fact]
        public void ReloadWithAnIdNoLongerInTheSchemaDropsThatAchievement()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));
            Assert.Equal(3, manager.AchievementCount);

            var fewer = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 0 },
            };
            manager.Load(new UserGameStatsSchema(fewer, Enumerable.Empty<StatDefinition>()));

            Assert.Equal(1, manager.AchievementCount);
            Assert.Equal("ACH_A", manager.Achievements[0].Id);
        }

        [Fact]
        public void ModifiedCountCombinesAchievementAndStatisticEditsAndTracksEitherKindAlone()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            Assert.Equal(0, manager.ModifiedCount);

            // A statistic edit alone must move the combined count -- this is exactly the
            // path that, before M-10, only ever raised ModifiedStatisticCount, leaving a
            // chip bound to ModifiedCount alone stuck reporting pending achievements only.
            manager.Statistics[0].ValueText = "55";
            Assert.Equal(1, manager.ModifiedCount);

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            Assert.Equal(2, manager.ModifiedCount);
        }

        [Fact]
        public void StatisticEditAloneRaisesModifiedCountChanged()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            var raised = new List<string>();
            manager.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            manager.Statistics[0].ValueText = "55";

            Assert.Contains(nameof(AchievementManagerViewModel.ModifiedCount), raised);
        }

        [Fact]
        public void DisconnectGatesEveryCommandAndClearsBusyState()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));
            manager.Achievements[0].IsUnlocked = !manager.Achievements[0].IsUnlocked;

            Assert.True(manager.ReloadCommand.CanExecute(null));
            Assert.True(manager.ResetAllCommand.CanExecute(null));
            Assert.True(manager.UnlockAllCommand.CanExecute(null));
            Assert.True(manager.StoreCommand.CanExecute(null));

            steam.SimulateDisconnect();

            Assert.True(manager.IsSteamConnected == false && manager.IsSteamDisconnected);
            Assert.Equal(manager.DisconnectedMessage, manager.Status);
            Assert.False(manager.StoreCommand.CanExecute(null));
            Assert.False(manager.ReloadCommand.CanExecute(null));
            Assert.False(manager.UnlockAllCommand.CanExecute(null));
            Assert.False(manager.LockAllCommand.CanExecute(null));
            Assert.False(manager.InvertAllCommand.CanExecute(null));
            Assert.False(manager.ResetAllCommand.CanExecute(null));
        }

        [Fact]
        public void ApplyFilterRaisesExactlyOneCollectionChangedPerFilterChange()
        {
            const int total = 3000;
            FakeStats steam = new() { InstallPath = null };
            var achievements = new List<AchievementDefinition>();
            for (var i = 0; i < total; i++)
            {
                var id = $"ACH_{i:D4}";
                achievements.Add(new AchievementDefinition { Id = id, Name = $"Achievement {i:D4}" });
                steam.SeedAchievement(id, i % 2 == 0);
            }

            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(achievements, Enumerable.Empty<StatDefinition>()));
            Assert.Equal(total, manager.Achievements.Count);

            var events = new List<NotifyCollectionChangedAction>();
            manager.Achievements.CollectionChanged += (_, e) => events.Add(e.Action);

            manager.SearchText = "0123";
            Assert.Single(events);
            Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);

            events.Clear();
            manager.Filter = AchievementFilter.Unlocked;
            Assert.Single(events);
            Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);
        }

        // ============================ sorting ============================

        [Fact]
        public void DefaultSortOrderPreservesSchemaOrder()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            Assert.Equal(new[] { "ACH_A", "ACH_B", "ACH_C" }, manager.Achievements.Select(a => a.Id));
        }

        [Fact]
        public void SortOrderAlphabeticalOrdersByName()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.SortOrder = AchievementSortOrder.Alphabetical;

            // Alpha, Beta, Gamma -- already alphabetical, so this also proves the sort did
            // not just leave the schema order untouched by coincidence.
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, manager.Achievements.Select(a => a.Name));
        }

        [Fact]
        public void SortOrderUnlockStatusPutsLockedAchievementsFirst()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam)); // ACH_B starts unlocked; A and C start locked

            manager.SortOrder = AchievementSortOrder.UnlockStatus;

            var ids = manager.Achievements.Select(a => a.Id).ToList();
            Assert.Equal(new[] { "ACH_A", "ACH_C", "ACH_B" }, ids);
        }

        [Fact]
        public void SortOrderRarityPutsTheRarestFirstAndUnknownRarityLast()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            var a = manager.Achievements.Single(x => x.Id == "ACH_A");
            var b = manager.Achievements.Single(x => x.Id == "ACH_B");
            // ACH_C is deliberately left without a rarity value.
            a.RarityPercentage = 12.0;
            b.RarityPercentage = 1.4;

            manager.SortOrder = AchievementSortOrder.Rarity;

            Assert.Equal(new[] { "ACH_B", "ACH_A", "ACH_C" }, manager.Achievements.Select(x => x.Id));
        }

        [Fact]
        public void SortOrderHiddenStatusPutsHiddenAchievementsFirst()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Permission = 0, IsHidden = false },
                new() { Id = "ACH_B", Name = "Beta", Permission = 0, IsHidden = true },
            };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(definitions, Enumerable.Empty<StatDefinition>()));

            manager.SortOrder = AchievementSortOrder.HiddenStatus;

            Assert.Equal(new[] { "ACH_B", "ACH_A" }, manager.Achievements.Select(a => a.Id));
        }

        // ============================ filtering ============================

        [Fact]
        public void FilterHiddenShowsOnlyHiddenAchievements()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Permission = 0, IsHidden = false },
                new() { Id = "ACH_B", Name = "Beta", Permission = 0, IsHidden = true },
            };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(definitions, Enumerable.Empty<StatDefinition>()));

            manager.Filter = AchievementFilter.Hidden;

            Assert.Single(manager.Achievements);
            Assert.Equal("ACH_B", manager.Achievements[0].Id);
        }

        [Fact]
        public void FilterUltraRareShowsOnlyAchievementsUnderTheThreshold()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.Achievements.Single(a => a.Id == "ACH_A").RarityPercentage = 1.4;
            manager.Achievements.Single(a => a.Id == "ACH_B").RarityPercentage = 42.0;
            // ACH_C is left with no rarity value at all.

            manager.Filter = AchievementFilter.UltraRare;

            Assert.Single(manager.Achievements);
            Assert.Equal("ACH_A", manager.Achievements[0].Id);
        }

        [Fact]
        public void SortAndFilterChangesPreserveAPendingEdit()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            Assert.True(manager.IsModified);

            manager.SortOrder = AchievementSortOrder.Alphabetical;
            manager.Filter = AchievementFilter.All;
            manager.SortOrder = AchievementSortOrder.Rarity;
            manager.Filter = AchievementFilter.Locked;
            manager.Filter = AchievementFilter.All;

            Assert.True(manager.IsModified);
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked);
        }

        // ============================ hidden reveal ============================

        [Fact]
        public void RevealHiddenAchievementsTogglePropagatesToEveryAchievement()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Permission = 0, IsHidden = true },
            };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(definitions, Enumerable.Empty<StatDefinition>()));

            var achievement = manager.Achievements[0];
            Assert.NotEqual("Alpha", achievement.DisplayName);

            manager.RevealHiddenAchievements = true;
            Assert.Equal("Alpha", achievement.DisplayName);

            manager.RevealHiddenAchievements = false;
            Assert.NotEqual("Alpha", achievement.DisplayName);
        }

        [Fact]
        public void ANewlyLoadedAchievementRespectsAnAlreadyActiveRevealToggle()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            var definitions = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha", Permission = 0, IsHidden = true },
            };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RevealHiddenAchievements = true;

            manager.Load(new UserGameStatsSchema(definitions, Enumerable.Empty<StatDefinition>()));

            Assert.Equal("Alpha", manager.Achievements[0].DisplayName);
        }

        // ============================ rarity population ============================

        [Fact]
        public async Task LoadRequestsGlobalPercentagesAndPopulatesThemOnceAvailable()
        {
            FakeStats steam = new() { InstallPath = null, GlobalPercentagesAvailable = false };
            steam.SeedGlobalPercentage("ACH_A", 1.4);
            steam.SeedGlobalPercentage("ACH_B", 55.0);
            steam.SeedGlobalPercentage("ACH_C", 30.0);

            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(5);
            manager.Load(BuildSchema(steam));

            Assert.True(steam.RequestGlobalAchievementPercentagesCallCount >= 1);
            Assert.Null(manager.Achievements.Single(a => a.Id == "ACH_A").RarityPercentage);

            // The cache "arrives" only now, matching how Steam answers asynchronously.
            steam.GlobalPercentagesAvailable = true;

            var achievement = manager.Achievements.Single(a => a.Id == "ACH_A");
            for (var i = 0; i < 100 && achievement.RarityPercentage.HasValue == false; i++)
            {
                await Task.Delay(10);
            }

            Assert.Equal(1.4, achievement.RarityPercentage);
            Assert.Equal(55.0, manager.Achievements.Single(a => a.Id == "ACH_B").RarityPercentage);
        }

        [Fact]
        public async Task RarityPollingGivesUpQuietlyWhenNothingEverBecomesAvailable()
        {
            FakeStats steam = new() { InstallPath = null, GlobalPercentagesAvailable = false };

            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(2);
            manager.Load(BuildSchema(steam));

            // Ten attempts at 2ms plus scheduling slack; generous so this isn't flaky.
            await Task.Delay(500);

            Assert.Null(manager.Achievements.Single(a => a.Id == "ACH_A").RarityPercentage);
            Assert.False(manager.IsBusy);
        }

        // ============================ queued store ============================

        [Fact]
        public async Task QueuedStoreProcessesEachAchievementIndividually()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Equal(new[] { "ACH_A", "ACH_C" }, steam.StoredAchievements);
            // One StoreStats call per achievement, not one for the whole batch.
            Assert.Equal(2, steam.StoreCallCount);
            Assert.False(manager.IsModified);
            Assert.Equal(2, manager.QueuedStoreCompleted);
            Assert.Equal(2, manager.QueuedStoreTotal);
            Assert.False(manager.IsQueuedStoreRunning);
        }

        [Fact]
        public async Task QueuedStoreIncludesPendingStatisticsAlongsideTheFirstAchievement()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Statistics[0].ValueText = "55";

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Equal(new[] { "kills" }, steam.StoredStats);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public async Task QueuedStoreCanBeCancelledPartwayThroughWithoutLosingWhatAlreadyStored()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            // The pause before the second item lasts longer than the test, so the cancel always
            // lands in it rather than racing it on a busy runner.
            manager.QueuedStoreDelayForTesting = TimeSpan.FromHours(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);

            // The first item stores and the run waits out the pause; cancel it there.
            Assert.True(SpinUntil(() => steam.StoredAchievements.Count == 1), "The first item was never stored.");
            Assert.True(manager.IsQueuedStoreRunning);
            manager.CancelQueuedStoreCommand.Execute(null);

            // Bounded: a cancel that failed to stop the run would otherwise wait out the hour.
            await run.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Single(steam.StoredAchievements);
            Assert.Equal("ACH_A", steam.StoredAchievements[0]);
            Assert.False(manager.IsQueuedStoreRunning);

            // The un-stored achievement's edit is still pending, not silently discarded.
            Assert.True(manager.IsModified);
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_C").IsModified);
        }

        [Fact]
        public async Task QueuedStoreStopsOnAStoreFailureAndLeavesTheEditPending()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            var failures = new List<string>();
            manager.ErrorRaised += failures.Add;

            steam.StoreSucceeds = false;

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.NotEmpty(failures);
            Assert.False(manager.IsQueuedStoreRunning);
            Assert.Equal(0, manager.QueuedStoreCompleted);
            Assert.True(manager.IsModified);
        }

        [Fact]
        public void QueuedStoreCommandCannotExecuteWithNothingPending()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            Assert.False(manager.QueuedStoreCommand.CanExecute(null));
        }

        // ==================== queued store availability (F-06) ====================
        //
        // A queued store paces achievements; the statistics it carries ride along with the
        // first of them. With no achievement staged there is nothing to pace and nothing for
        // the statistics to ride on, so the command must say so by being unavailable rather
        // than by accepting the click and doing nothing.

        [Fact]
        public void QueuedStoreIsUnavailableWhenOnlyStatisticsAreModified()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildQueueableSchema(steam));

            manager.Statistics[0].ValueText = "55";

            Assert.True(manager.IsModified);
            Assert.Equal(0, manager.ModifiedAchievementCount);
            Assert.Equal(1, manager.ModifiedStatisticCount);

            // The queued store cannot carry this, and says so.
            Assert.False(manager.QueuedStoreCommand.CanExecute(null));

            // The ordinary store can, so the edit is not stranded.
            Assert.True(manager.StoreCommand.CanExecute(null));
        }

        [Fact]
        public async Task AStatisticsOnlyEditIsStillStoredByTheOrdinaryStore()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildQueueableSchema(steam));

            manager.Statistics[0].ValueText = "55";

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Equal(new[] { "kills" }, steam.StoredStats);
            Assert.Single(infos);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public void QueuedStoreBecomesAvailableAsSoonAsAnAchievementIsStaged()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildQueueableSchema(steam));

            manager.Statistics[0].ValueText = "55";
            Assert.False(manager.QueuedStoreCommand.CanExecute(null));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            Assert.True(manager.QueuedStoreCommand.CanExecute(null));

            // And back again when the achievement edit is withdrawn.
            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = false;
            Assert.False(manager.QueuedStoreCommand.CanExecute(null));
        }

        [Fact]
        public async Task AQueuedStoreWithAnAchievementStillCarriesThePendingStatistics()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Statistics[0].ValueText = "55";

            Assert.True(manager.QueuedStoreCommand.CanExecute(null));

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Equal(new[] { "ACH_A" }, steam.StoredAchievements);
            Assert.Equal(new[] { "kills" }, steam.StoredStats);
            Assert.False(manager.IsModified);
        }

        // ==================== modal re-entrancy (F-11) ====================

        /// <summary>
        /// Stands in for a real message box, which pumps the dispatcher while it is open and so
        /// lets the callback timer deliver a redelivered schema underneath the question. This
        /// rebuilds the lists at exactly that moment.
        /// </summary>
        private sealed class ReentrantDialogService : IDialogService
        {
            private readonly Queue<bool> _Answers = new();
            private readonly Action _WhileTheQuestionIsOpen;

            public ReentrantDialogService(Action whileTheQuestionIsOpen, params bool[] answers)
            {
                this._WhileTheQuestionIsOpen = whileTheQuestionIsOpen;
                foreach (var answer in answers)
                {
                    this._Answers.Enqueue(answer);
                }
            }

            public Task<bool> ShowConfirmationAsync(string title, string message, DialogSeverity severity)
            {
                this._WhileTheQuestionIsOpen();
                return Task.FromResult(this._Answers.Count > 0 && this._Answers.Dequeue());
            }

            public Task<string> ShowSaveFileAsync(string suggestedFileName) => Task.FromResult<string>(null);

            public Task<string> ShowOpenFileAsync() => Task.FromResult<string>(null);
        }

        /// <summary>
        /// A modal confirmation is not atomic with respect to the state it is confirming: Steam
        /// can redeliver stats while the question is on screen. The reset itself does not read
        /// the rebuilt lists, so this stays correct -- and this pins that, so a future
        /// confirmation that does depend on them cannot inherit the assumption silently.
        /// </summary>
        /// <summary>
        /// The callback pump runs underneath a modal dialog, so Steam can go away while the
        /// three questions are up. The reset is irreversible; it is not sent on the strength of a
        /// check made before the first of them.
        /// </summary>
        [Fact]
        public async Task SteamGoingAwayDuringTheResetQuestionsMeansNoResetIsSent()
        {
            FakeStats steam = new() { InstallPath = null };
            ReentrantDialogService dialogs = new(
                () =>
                {
                    if (steam.IsConnected == true)
                    {
                        steam.SimulateDisconnect();
                    }
                },
                true,
                true,
                true);
            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));
            var errors = new List<string>();
            manager.ErrorRaised += errors.Add;

            await manager.ResetAllCommand.ExecuteAsync(null);

            Assert.Equal(0, steam.ResetCallCount);
            Assert.Contains(errors, e => e.Contains("nothing was reset"));
        }

        [Fact]
        public async Task AScheduleReloadDuringTheResetConfirmationDoesNotDisturbTheReset()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = null;
            var schema = BuildSchema(steam);

            var reloads = 0;
            ReentrantDialogService dialogs = new(
                () =>
                {
                    reloads++;
                    manager.Load(schema);
                },
                true,
                true,
                true);

            manager = new(steam, dialogs);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(schema);

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            await manager.ResetAllCommand.ExecuteAsync(null);

            // The reload really did land underneath each question.
            Assert.Equal(3, reloads);

            // And the reset went through exactly once, with the answer the user gave.
            Assert.Equal(1, steam.ResetCallCount);
            Assert.True(steam.LastResetIncludedAchievements);

            // The lists are intact rather than doubled or emptied by the rebuilds.
            Assert.Equal(3, manager.AchievementCount);
            Assert.Equal(1, manager.StatisticCount);
        }

        // ==================== queued store lifecycle (F-02, F-01) ====================

        // These rely on a property of the queue rather than on timing: RunQueuedStoreAsync runs
        // synchronously through its first achievement -- set, store, accept -- and only yields
        // at the delay between items. So by the time ExecuteAsync hands back a task, exactly one
        // item has been written and the queue is parked, which is a deterministic seam to act
        // on. Nothing here sleeps waiting for a state to arrive.

        /// <summary>
        /// Closing the screen has to stop the queue. The queue's own cancellation source is
        /// linked to the shutdown token precisely so that <see cref="AchievementManagerViewModel.Shutdown"/>
        /// reaches the delay it is parked on; without that link it woke up and carried on
        /// writing to a service the shell was already disposing.
        /// </summary>
        [Fact]
        public async Task ShutdownStopsTheQueueFromWritingAnyFurtherItem()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            // Long enough that a queue ignoring shutdown would still be waiting rather than
            // racing the assertions; cancellation, not expiry, is what ends this wait.
            manager.QueuedStoreDelayForTesting = TimeSpan.FromSeconds(2);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_B").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);

            // Written before shutdown: the queue got exactly one item through.
            var storedBeforeShutdown = steam.StoredAchievements.Count;
            Assert.Equal(1, storedBeforeShutdown);
            Assert.True(manager.IsQueuedStoreRunning);

            manager.Shutdown();

            await run;

            // Written after shutdown: none. This is the distinction that matters -- not that
            // the task eventually completed, but that the count never moved past where
            // shutdown found it.
            Assert.Equal(storedBeforeShutdown, steam.StoredAchievements.Count);
            Assert.Equal(1, steam.StoreCallCount);
            Assert.False(manager.IsQueuedStoreRunning);

            // The items the queue never reached keep their pending edits rather than being
            // silently accepted on the way out.
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_B").IsModified);
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_C").IsModified);
        }

        /// <summary>
        /// The same link seen from the other side: a queue started once shutdown has already
        /// happened is created from an already-cancelled token and must not write at all.
        /// </summary>
        [Fact]
        public async Task AQueuedStoreStartedAfterShutdownWritesNothing()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            manager.Shutdown();

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Empty(steam.StoredAchievements);
            Assert.Equal(0, steam.StoreCallCount);
            Assert.False(manager.IsQueuedStoreRunning);
        }

        /// <summary>
        /// Steam redelivers user stats on its own schedule, including while a queued store is
        /// parked between items -- the queue's own StoreStats calls provoke exactly that. The
        /// load that redelivery drives must not be able to report itself idle on the queue's
        /// behalf: doing so re-enabled Reset All Stats, which is irreversible, with the queue
        /// still writing.
        /// </summary>
        [Fact]
        public async Task AReloadDuringAQueuedStoreCannotClearTheQueuesBusyStateOrReEnableCommands()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);

            // One schema instance, loaded twice: the reload re-reads each value from Steam, so
            // it sees what the queue has actually stored rather than a re-seeded fixture.
            var schema = BuildQueueableSchema(steam);
            manager.Load(schema);

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.True(manager.IsQueuedStoreRunning);
            Assert.True(manager.IsBusy);
            var progressStatus = manager.Status;

            // Exactly what a redelivered UserStatsReceived ends up doing.
            manager.Load(schema);

            // The invariant: the queue owns its half of the busy state, so a load finishing
            // underneath it cannot report the screen idle.
            Assert.True(manager.IsQueuedStoreRunning);
            Assert.True(manager.IsBusy);

            Assert.False(manager.StoreCommand.CanExecute(null));
            Assert.False(manager.ReloadCommand.CanExecute(null));
            Assert.False(manager.ResetAllCommand.CanExecute(null));
            Assert.False(manager.UnlockAllCommand.CanExecute(null));
            Assert.False(manager.ExportSnapshotCommand.CanExecute(null));

            // The queue is still narrating its own progress, not an idle count.
            Assert.Equal(progressStatus, manager.Status);

            await run;

            // And once it is genuinely finished, the screen returns to a normal idle state.
            Assert.False(manager.IsQueuedStoreRunning);
            Assert.False(manager.IsBusy);
            Assert.True(manager.ReloadCommand.CanExecute(null));
            Assert.True(manager.ResetAllCommand.CanExecute(null));
            Assert.Equal(new[] { "ACH_A", "ACH_C" }, steam.StoredAchievements);
            Assert.False(manager.IsModified);
        }

        /// <summary>
        /// The composed busy state has to survive being used more than once: a second queue
        /// after a first has completed must gate commands exactly as the first one did.
        /// </summary>
        [Fact]
        public async Task ASecondQueuedStoreAfterAReloadGatesCommandsTheSameWay()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);

            var schema = BuildQueueableSchema(steam);
            manager.Load(schema);

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;
            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.False(manager.IsBusy);
            Assert.True(manager.ReloadCommand.CanExecute(null));

            // A reload between the two runs, as a redelivery would produce.
            manager.Load(schema);
            Assert.False(manager.IsBusy);

            // Two pending edits, so the second queue actually parks between items the way the
            // first did -- a single-item queue never reaches the delay and would finish
            // synchronously, leaving nothing mid-flight to assert against.
            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = false;
            manager.Achievements.First(a => a.Id == "ACH_B").IsUnlocked = true;
            var second = manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.True(manager.IsQueuedStoreRunning);
            Assert.True(manager.IsBusy);
            Assert.False(manager.ResetAllCommand.CanExecute(null));

            // A redelivery lands inside the second queue too, not just between the runs: the
            // ownership has to hold on every run, not only the first.
            manager.Load(schema);
            Assert.True(manager.IsQueuedStoreRunning);
            Assert.True(manager.IsBusy);
            Assert.False(manager.ResetAllCommand.CanExecute(null));

            await second;

            Assert.False(manager.IsBusy);
            Assert.True(manager.ResetAllCommand.CanExecute(null));
            Assert.False(manager.IsModified);
            Assert.Equal(
                new[] { "ACH_A", "ACH_C", "ACH_A", "ACH_B" },
                steam.StoredAchievements);
        }

        // ==================== store confirmation (F-04) ====================
        //
        // StoreStats' own return value says only that the request was accepted locally. Steam's
        // actual verdict arrives afterwards on UserStatsStored, and on an invalid-parameter
        // result Steam has already rolled the values back. These fix that the application waits
        // for the verdict instead of speaking for it.

        /// <summary>
        /// The original F-04 failure mode, stated as a test: a store Steam accepts locally and
        /// then refuses must never be reported as stored. Before the confirmation was observed,
        /// the success message was emitted the moment StoreStats returned true.
        /// </summary>
        [Fact]
        public async Task AStoreAcceptedLocallyButRejectedBySteamIsNeverReportedAsStored()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var infos = new List<string>();
            var errors = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            // Accepted locally...
            Assert.Equal(1, steam.StoreCallCount);
            // ...and nothing claimed on the strength of it.
            Assert.Empty(infos);
            Assert.True(manager.IsBusy);

            // Steam's verdict: k_EResultInvalidParam -- one or more values broke a constraint,
            // and Steam has restored its own.
            steam.RaiseStatsStored(8);

            Assert.Empty(infos);
            Assert.Single(errors);
            Assert.Contains("rejected", errors[0]);

            // The edit is left staged: Steam kept nothing, so discarding what the user typed
            // would lose work that was never actually applied anywhere.
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_A").IsModified);
        }

        [Fact]
        public async Task AStoreIsReportedOnlyOnceSteamHasConfirmedIt()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Statistics[0].ValueText = "55";

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            // Dispatched but unconfirmed: still pending, still busy, still silent.
            Assert.Empty(infos);
            Assert.True(manager.IsModified);
            Assert.True(manager.IsBusy);

            steam.RaiseStatsStored(1);

            Assert.Single(infos);
            Assert.Contains("Stored", infos[0]);
            Assert.False(manager.IsModified);
            Assert.False(manager.IsBusy);
        }

        [Fact]
        public async Task ADuplicateConfirmationDoesNotReportTheStoreTwice()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var infos = new List<string>();
            var errors = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            steam.RaiseStatsStored(1);
            steam.RaiseStatsStored(1);
            steam.RaiseStatsStored(1);

            Assert.Single(infos);
            Assert.Empty(errors);
            Assert.False(manager.IsModified);
        }

        /// <summary>
        /// Steam attaches no operation identity to a store confirmation, so the protection that
        /// is actually achievable is this one: a verdict arriving when nothing is outstanding
        /// must be dropped, never banked to settle a store dispatched afterwards.
        /// </summary>
        [Fact]
        public async Task AConfirmationArrivingWithNothingOutstandingCannotSettleALaterStore()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            // Unsolicited, or redelivered from something this view model never sent.
            steam.RaiseStatsStored(1);
            Assert.Empty(infos);

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);

            // The earlier verdict must not count for this store.
            Assert.Empty(infos);
            Assert.True(manager.IsBusy);
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_A").IsModified);

            steam.RaiseStatsStored(1);

            Assert.Single(infos);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public async Task AStoreRefusedOutrightFailsImmediatelyWithoutWaitingForAConfirmation()
        {
            FakeStats steam = new() { InstallPath = null, StoreSucceeds = false, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var infos = new List<string>();
            var errors = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            // Nothing was dispatched, so nothing is owed: the screen must not sit waiting.
            Assert.Single(errors);
            Assert.Empty(infos);
            Assert.False(manager.IsBusy);
            Assert.Equal(0, steam.StoreConfirmationCount);
        }

        [Fact]
        public async Task AStoreAwaitingConfirmationHoldsTheScreenAndGatesCommands()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.True(manager.IsBusy);
            Assert.Contains("Saving", manager.Status);
            Assert.False(manager.StoreCommand.CanExecute(null));
            Assert.False(manager.ReloadCommand.CanExecute(null));
            Assert.False(manager.ResetAllCommand.CanExecute(null));

            steam.RaiseStatsStored(1);

            Assert.False(manager.IsBusy);
            Assert.True(manager.ReloadCommand.CanExecute(null));
            Assert.True(manager.ResetAllCommand.CanExecute(null));
        }

        [Fact]
        public async Task DisconnectingWhileAwaitingConfirmationDoesNotLeaveTheScreenSaving()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var infos = new List<string>();
            var errors = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.ErrorRaised += errors.Add;

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(manager.IsBusy);

            steam.SimulateDisconnect();

            // A verdict is never coming now. Saying so beats waiting for it forever, and beats
            // claiming a success nobody confirmed.
            Assert.False(manager.IsBusy);
            Assert.Empty(infos);
            Assert.Contains(errors, e => e.Contains("disconnected"));
        }

        [Fact]
        public async Task ShutdownWhileAwaitingConfirmationNeverClaimsTheStoreSucceeded()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            await manager.StoreCommand.ExecuteAsync(null);

            manager.Shutdown();

            // Whatever Steam decides now reaches nothing: the screen is gone and the store was
            // abandoned, not completed.
            steam.RaiseStatsStored(1);

            Assert.Empty(infos);
        }

        [Fact]
        public async Task AQueuedStoreRefusedBySteamDoesNotClaimItStoredWhatItSent()
        {
            // Auto-confirming with k_EResultInvalidParam: every item this run dispatches is
            // accepted locally and then refused.
            FakeStats steam = new() { InstallPath = null, StoreConfirmationResult = 8 };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            var infos = new List<string>();
            var errors = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.ErrorRaised += errors.Add;

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.DoesNotContain(infos, i => i.Contains("Stored"));
            Assert.Contains(errors, e => e.Contains("rejected"));

            // The message says the changes are still pending, and they are: the refused item was
            // never accepted, and the run sent nothing after it.
            Assert.Equal(1, steam.StoreCallCount);
            Assert.Equal(2, manager.ModifiedAchievementCount);

            // ...including once the reload the refusal asks for comes back with what Steam put
            // back. It used to find the refused item already accepted, nothing pending to keep,
            // and drop the user's unlock.
            steam.SeedAchievement("ACH_A", false);
            manager.Load(BuildQueueableSchema(steam));
            var alpha = manager.Achievements.First(a => a.Id == "ACH_A");
            Assert.True(alpha.IsUnlocked);
            Assert.True(alpha.IsModified);
        }

        /// <summary>
        /// A queued run counts an item as stored on Steam's verdict, not on sending it, and does
        /// not send the next item until that verdict is in. It used to accept each item the
        /// moment it was sent and carry on, so an item Steam then refused had already been shown
        /// as stored -- and the verdicts still owed after the run had to be kept apart from any
        /// store the user started next.
        /// </summary>
        [Fact]
        public async Task AQueuedRunWaitsForEachItemsVerdictBeforeSendingTheNext()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            var alpha = manager.Achievements.First(a => a.Id == "ACH_A");
            var gamma = manager.Achievements.First(a => a.Id == "ACH_C");
            alpha.IsUnlocked = true;
            gamma.IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);

            // Sent, not yet answered: nothing counted as stored, and nothing more sent.
            Assert.Equal(1, steam.StoreCallCount);
            Assert.Equal(0, manager.QueuedStoreCompleted);
            Assert.True(alpha.IsModified);
            Assert.True(manager.IsQueuedStoreRunning);

            steam.RaiseStatsStored(1);
            Assert.False(alpha.IsModified);
            Assert.True(SpinUntil(() => steam.StoreCallCount == 2), "The second item was never sent.");
            Assert.Equal(1, manager.QueuedStoreCompleted);
            Assert.True(gamma.IsModified);

            steam.RaiseStatsStored(1);
            await run;

            Assert.False(gamma.IsModified);
            Assert.False(manager.IsBusy);
            Assert.Contains("Stored 2 of 2 achievements.", infos);
        }

        /// <summary>
        /// Waits for a condition that another thread makes true. Generous on purpose: a loaded
        /// machine may be slow, never early.
        /// </summary>
        private static bool SpinUntil(Func<bool> condition) =>
            System.Threading.SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10));

        /// <summary>
        /// Clearing an abandoned store changes the composed busy state, and a bound busy
        /// indicator only learns that from a notification. Without one the screen kept showing
        /// the spinner for the rest of the session.
        /// </summary>
        [Fact]
        public async Task DisconnectingWhileAwaitingConfirmationAnnouncesTheBusyStateChange()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var busyChanges = 0;
            manager.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AchievementManagerViewModel.IsBusy))
                {
                    busyChanges++;
                }
            };

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(manager.IsBusy);
            var announcedBeforeDisconnect = busyChanges;

            steam.SimulateDisconnect();

            Assert.False(manager.IsBusy);
            Assert.True(
                busyChanges > announcedBeforeDisconnect,
                "IsBusy went false without telling its bindings; the busy indicator would stay on screen.");
        }

        [Fact]
        public async Task AQueuedStoreSteamConfirmsStillReportsNormally()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.QueuedStoreDelayForTesting = TimeSpan.FromMilliseconds(1);
            manager.RarityPollIntervalForTesting = TimeSpan.FromMilliseconds(1);
            manager.Load(BuildQueueableSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked = true;

            var infos = new List<string>();
            var errors = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.ErrorRaised += errors.Add;

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Contains(infos, i => i.Contains("Stored"));
            Assert.Empty(errors);
            Assert.Equal(2, steam.StoreConfirmationCount);
        }

        // ============================ snapshot export/import ============================

        [Fact]
        public void BuildSnapshotCapturesTheCurrentlyPendingAchievementAndStatisticState()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            // ACH_A starts locked; stage it unlocked without storing.
            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;
            manager.Statistics[0].ValueText = "55";

            var snapshot = manager.BuildSnapshot();

            Assert.Equal(480u, snapshot.AppId);
            Assert.True(snapshot.Achievements.Single(a => a.Id == "ACH_A").IsAchieved);
            // Still unstored, so there is no real unlock time to report yet.
            Assert.Null(snapshot.Achievements.Single(a => a.Id == "ACH_A").UnlockTime);
            // ACH_B was already stored as achieved by BuildSchema, with a real unlock time.
            Assert.Equal(new DateTime(2024, 1, 1), snapshot.Achievements.Single(a => a.Id == "ACH_B").UnlockTime);
            Assert.Equal(55, snapshot.Statistics.Single(s => s.Id == "kills").Value);
        }

        [Fact]
        public void ImportRejectsASnapshotRecordedForADifferentApp()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            var errors = new List<string>();
            manager.ErrorRaised += errors.Add;

            var snapshot = new GameSnapshot
            {
                AppId = 999,
                Achievements = new List<AchievementSnapshotEntry> { new() { Id = "ACH_A", IsAchieved = true } },
            };

            var applied = manager.TryApplySnapshot(snapshot);

            Assert.False(applied);
            Assert.Single(errors);
            Assert.Contains("999", errors[0]);
            Assert.False(manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public void ImportStagesMatchingAchievementsAndStatisticsWithoutStoringToSteam()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));
            manager.AllowStatEditing = true;

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            var snapshot = new GameSnapshot
            {
                AppId = manager.AppId,
                Achievements = new List<AchievementSnapshotEntry>
                {
                    new() { Id = "ACH_A", IsAchieved = true },
                    new() { Id = "ACH_B", IsAchieved = false },
                },
                Statistics = new List<StatisticSnapshotEntry> { new() { Id = "kills", Value = 55 } },
            };

            var applied = manager.TryApplySnapshot(snapshot);

            Assert.True(applied);
            Assert.True(manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked);
            Assert.False(manager.Achievements.First(a => a.Id == "ACH_B").IsUnlocked);
            Assert.Equal("55", manager.Statistics[0].ValueText);
            Assert.True(manager.IsModified);
            // Staged for review only -- nothing has actually reached Steam.
            Assert.Equal(0, steam.StoreCallCount);
            Assert.NotEmpty(infos);
        }

        [Fact]
        public void ImportSilentlySkipsAProtectedAchievementJustLikeABulkToggleWould()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam)); // ACH_C is protected (Permission = 1).

            var rejections = 0;
            manager.ProtectedChangeRejected += _ => rejections++;

            var snapshot = new GameSnapshot
            {
                AppId = manager.AppId,
                Achievements = new List<AchievementSnapshotEntry> { new() { Id = "ACH_C", IsAchieved = true } },
            };

            manager.TryApplySnapshot(snapshot);

            Assert.False(manager.Achievements.First(a => a.Id == "ACH_C").IsUnlocked);
            Assert.Equal(0, rejections);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public void ImportSkipsIdsThatAreNotPartOfTheLoadedSchema()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            var snapshot = new GameSnapshot
            {
                AppId = manager.AppId,
                Achievements = new List<AchievementSnapshotEntry> { new() { Id = "ACH_NOPE", IsAchieved = true } },
                Statistics = new List<StatisticSnapshotEntry> { new() { Id = "not-a-real-stat", Value = 1 } },
            };

            var applied = manager.TryApplySnapshot(snapshot);

            Assert.True(applied);
            Assert.False(manager.IsModified);
            Assert.Contains(infos, m => m.Contains("did not match"));
        }

        [Fact]
        public async Task ExportSnapshotCommandWritesAFileAtTheDialogChosenPath()
        {
            FakeStats steam = new() { InstallPath = null };
            var dialogs = new FakeDialogService();
            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(BuildSchema(steam));

            manager.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var path = Path.Combine(Path.GetTempPath(), $"sam-export-{Guid.NewGuid():N}.json");
            dialogs.SaveFilePathToReturn = path;
            try
            {
                var infos = new List<string>();
                manager.InfoRaised += infos.Add;

                await manager.ExportSnapshotCommand.ExecuteAsync(null);

                Assert.True(File.Exists(path));
                var snapshot = GameSnapshotSerializer.FromJson(File.ReadAllText(path));
                Assert.Equal(480u, snapshot.AppId);
                Assert.True(snapshot.Achievements.Single(a => a.Id == "ACH_A").IsAchieved);
                Assert.NotEmpty(infos);
            }
            finally
            {
                if (File.Exists(path) == true)
                {
                    File.Delete(path);
                }
            }
        }

        [Fact]
        public async Task ExportSnapshotCommandDoesNothingWhenTheSaveDialogIsCancelled()
        {
            FakeStats steam = new() { InstallPath = null };
            var dialogs = new FakeDialogService();
            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(BuildSchema(steam));

            var infos = new List<string>();
            manager.InfoRaised += infos.Add;

            await manager.ExportSnapshotCommand.ExecuteAsync(null);

            Assert.Single(dialogs.SaveFilePrompts);
            Assert.Empty(infos);
        }

        [Fact]
        public async Task ImportSnapshotCommandAppliesAFileWrittenToDiskByExport()
        {
            FakeStats exportSteam = new() { InstallPath = null };
            var exportDialogs = new FakeDialogService();
            AchievementManagerViewModel exporter = new(exportSteam, exportDialogs);
            exporter.Load(BuildSchema(exportSteam));
            exporter.Achievements.First(a => a.Id == "ACH_A").IsUnlocked = true;

            var path = Path.Combine(Path.GetTempPath(), $"sam-import-{Guid.NewGuid():N}.csv");
            exportDialogs.SaveFilePathToReturn = path;
            try
            {
                await exporter.ExportSnapshotCommand.ExecuteAsync(null);

                FakeStats importSteam = new() { InstallPath = null };
                var importDialogs = new FakeDialogService { OpenFilePathToReturn = path };
                AchievementManagerViewModel importer = new(importSteam, importDialogs);
                importer.Load(BuildSchema(importSteam));

                Assert.False(importer.Achievements.First(a => a.Id == "ACH_A").IsUnlocked);

                await importer.ImportSnapshotCommand.ExecuteAsync(null);

                Assert.True(importer.Achievements.First(a => a.Id == "ACH_A").IsUnlocked);
                Assert.Equal(0, importSteam.StoreCallCount);
            }
            finally
            {
                if (File.Exists(path) == true)
                {
                    File.Delete(path);
                }
            }
        }

        [Fact]
        public async Task ImportRefusesAFileFarTooLargeToBeASnapshotWithoutReadingIt()
        {
            var path = Path.Combine(Path.GetTempPath(), $"sam-import-huge-{Guid.NewGuid():N}.json");
            using (var stream = new FileStream(path, FileMode.CreateNew))
            {
                // Sparse in practice: only the length matters to the check.
                stream.SetLength(AchievementManagerViewModel.MaximumSnapshotFileLength + 1);
            }

            try
            {
                FakeStats steam = new() { InstallPath = null };
                AchievementManagerViewModel manager = new(steam, new FakeDialogService { OpenFilePathToReturn = path });
                manager.Load(BuildSchema(steam));
                var errors = new List<string>();
                manager.ErrorRaised += errors.Add;

                await manager.ImportSnapshotCommand.ExecuteAsync(null);

                Assert.Contains(errors, e => e.Contains("too large"));
                Assert.False(manager.IsModified);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void ExportSnapshotCommandCannotExecuteBeforeAnythingIsLoaded()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());

            Assert.False(manager.ExportSnapshotCommand.CanExecute(null));

            manager.Load(BuildSchema(steam));

            Assert.True(manager.ExportSnapshotCommand.CanExecute(null));
        }

        // ============================ active account ============================

        [Fact]
        public void TheBadgeShowsSteamsPersonaNameAndAvatarForTheAccountTheWindowOpenedWith()
        {
            var avatar = FakeSteamAccount.TestAvatar(FakeSteamAccount.DefaultSteamId);
            FakeStats steam = new() { InstallPath = null, PersonaName = "Alice", AvatarReader = _ => AvatarRead.Of(avatar) };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());

            Assert.Equal(FakeSteamAccount.DefaultSteamId, manager.ActiveSteamId);
            Assert.Equal(SteamAccountState.Ready, manager.Account.State);
            Assert.Equal("Alice", manager.Account.DisplayName);
            Assert.Same(avatar, manager.Account.Avatar);
        }

        /// <summary>
        /// The check before each write already refuses a write to another account; the badge's own check
        /// also catches a switch between writes, so the window says so before the user edits anything.
        /// </summary>
        [Fact]
        public void AnAccountSwitchSeenByTheBadgeBetweenWritesTakesTheWindowOffline()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            steam.SignedInSteamId = FakeSteamAccount.DefaultSteamId + 1;
            for (var i = 0; i < SteamAccountViewModel.PollInterval * 2; i++)
            {
                manager.RunCallbacks();
            }

            Assert.Equal(SteamAccountState.AccountChanged, manager.Account.State);
            Assert.Null(manager.Account.Avatar);
            Assert.False(manager.IsSteamConnected);
            Assert.Equal(AchievementManagerViewModel._AccountChangedMessage, manager.DisconnectedMessage);
            Assert.False(manager.StoreCommand.CanExecute(null));
        }

        [Fact]
        public void ADisconnectClearsTheBadgeAsWellAsTheWindow()
        {
            var avatar = FakeSteamAccount.TestAvatar(FakeSteamAccount.DefaultSteamId);
            FakeStats steam = new() { InstallPath = null, AvatarReader = _ => AvatarRead.Of(avatar) };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());

            steam.SimulateDisconnect();

            Assert.Equal(SteamAccountState.Disconnected, manager.Account.State);
            Assert.Null(manager.Account.Avatar);
            Assert.False(manager.IsSteamConnected);
        }
        [Fact]
        public void AGameWithNoAchievementsSaysThatRatherThanBlamingTheSearch()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(Enumerable.Empty<AchievementDefinition>(), Enumerable.Empty<StatDefinition>()));

            Assert.True(manager.IsAchievementListEmpty);
            Assert.Equal("This game has no achievements", manager.AchievementsEmptyTitle);
            Assert.Contains("Steam lists none", manager.AchievementsEmptyDetail);

            Assert.True(manager.IsStatisticListEmpty);
            Assert.Equal("This game has no statistics", manager.StatisticsEmptyTitle);
        }

        [Fact]
        public void AnEmptyListCausedByTheSearchQuotesWhatWasTyped()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            Assert.False(manager.IsAchievementListEmpty);

            manager.SearchText = "nothing matches this";

            Assert.True(manager.IsAchievementListEmpty);
            Assert.Equal("No achievements match", manager.AchievementsEmptyTitle);
            Assert.Contains("nothing matches this", manager.AchievementsEmptyDetail);
            Assert.Contains("Esc", manager.AchievementsEmptyDetail);
        }

        [Fact]
        public void AnEmptyListCausedByTheFilterAloneSendsTheUserToTheFilter()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());

            // Every achievement unlocked, then filtered to Locked: nothing is left, and the
            // search box -- which the user never touched -- is not the reason.
            steam.SeedAchievement("ACH_A", true, new DateTime(2024, 1, 1));
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition> { new() { Id = "ACH_A", Name = "Alpha", Description = "first", Permission = 0 } },
                Enumerable.Empty<StatDefinition>()));

            manager.Filter = AchievementFilter.Locked;

            Assert.True(manager.IsAchievementListEmpty);
            Assert.Contains("filter", manager.AchievementsEmptyDetail);
            Assert.DoesNotContain("Esc", manager.AchievementsEmptyDetail);
        }

        [Fact]
        public void ASearchAndAFilterTogetherAreBothNamedAsThingsToClear()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            manager.Filter = AchievementFilter.Unlocked;
            manager.SearchText = "alph";

            Assert.True(manager.IsAchievementListEmpty);
            Assert.Contains("search", manager.AchievementsEmptyDetail);
            Assert.Contains("filter", manager.AchievementsEmptyDetail);
        }

        [Fact]
        public void ThereIsNoEmptyStateWhileALoadIsStillInFlight()
        {
            // The list is empty before the schema arrives, but saying "this game has no
            // achievements" then would be wrong on every single load.
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());

            manager.BeginLoad();

            Assert.True(manager.IsBusy);
            Assert.Empty(manager.Achievements);
            Assert.False(manager.IsAchievementListEmpty);
            Assert.False(manager.IsStatisticListEmpty);
        }

        [Fact]
        public void TheEmptyStateIsReReadWhenTheSearchChanges()
        {
            FakeStats steam = new() { InstallPath = null };
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(BuildSchema(steam));

            List<string> raised = new();
            manager.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            manager.SearchText = "nothing matches this";

            Assert.Contains(nameof(manager.IsAchievementListEmpty), raised);
            Assert.Contains(nameof(manager.AchievementsEmptyDetail), raised);
        }
    }
}
