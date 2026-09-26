using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SAM.Core.Snapshots;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// What the manager leaves behind in Steam when a store does not go through, and what it
    /// makes of a schema or a snapshot that is not quite well-formed.
    /// </summary>
    /// <remarks>
    /// Setting an achievement or a statistic only changes Steam's local copy; StoreStats commits
    /// everything set since the last store, whoever set it. So a batch abandoned part-way through
    /// must put back what it had already set -- otherwise the next store that succeeds, of
    /// anything at all, commits it too, while the screen shows it as never having happened.
    /// </remarks>
    public class AchievementManagerIntegrityTests
    {
        private static (FakeStats Steam, AchievementManagerViewModel Manager) Build()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            steam.SeedAchievement("ACH_C", false);
            steam.SeedInt("kills", 7);
            steam.SeedInt("deaths", 3);

            var achievements = new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha" },
                new() { Id = "ACH_B", Name = "Beta" },
                new() { Id = "ACH_C", Name = "Gamma" },
            };
            var stats = new List<StatDefinition>
            {
                new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 100 },
                new IntegerStatDefinition { Id = "deaths", DisplayName = "Deaths", MinValue = 0, MaxValue = 100 },
            };

            AchievementManagerViewModel manager = new(steam, new FakeDialogService())
            {
                QueuedStoreDelayForTesting = TimeSpan.Zero,
            };
            manager.Load(new UserGameStatsSchema(achievements, stats));
            return (steam, manager);
        }

        private static AchievementViewModel Achievement(AchievementManagerViewModel manager, string id) =>
            manager.Achievements.Single(a => a.Id == id);

        private static StatViewModel Statistic(AchievementManagerViewModel manager, string id) =>
            manager.Statistics.Single(s => s.Id == id);

        private static void StageEverything(AchievementManagerViewModel manager)
        {
            manager.UnlockAllCommand.Execute(null);
            Statistic(manager, "kills").ValueText = "50";
            Statistic(manager, "deaths").ValueText = "60";
        }

        [Fact]
        public async Task AnAchievementRefusedPartWayThroughAStoreRollsBackTheOnesAlreadySet()
        {
            var (steam, manager) = Build();
            var errors = new List<string>();
            manager.ErrorRaised += errors.Add;
            StageEverything(manager);
            steam.RefusedAchievementIds.Add("ACH_B");

            await manager.StoreCommand.ExecuteAsync(null);

            // ACH_A went through before ACH_B was refused, and was put back afterwards; ACH_C
            // and the statistics were never reached.
            Assert.Equal(new[] { ("ACH_A", true), ("ACH_A", false) }, steam.AchievementWrites);
            Assert.False(steam.AchievementState("ACH_A"));
            Assert.Empty(steam.StatWrites);
            Assert.Equal(0, steam.StoreCallCount);
            Assert.Single(errors);
        }

        [Fact]
        public async Task AStatisticRefusedPartWayThroughAStoreRollsBackEverythingAlreadySet()
        {
            var (steam, manager) = Build();
            StageEverything(manager);
            steam.RefusedStatIds.Add("deaths");

            await manager.StoreCommand.ExecuteAsync(null);

            foreach (var id in new[] { "ACH_A", "ACH_B", "ACH_C" })
            {
                Assert.False(steam.AchievementState(id), $"{id} was left set in Steam.");
            }

            Assert.Equal(7, steam.IntegerStat("kills"));
            Assert.Equal(3, steam.IntegerStat("deaths"));
            Assert.Equal(0, steam.StoreCallCount);

            // Steam's copy was put back; the statistic the user typed is still on screen,
            // staged, since Steam never took it.
            Assert.True(Statistic(manager, "kills").IsModified);
        }

        [Fact]
        public async Task AStoreStatsRefusalRollsBackEverythingTheStoreHadSet()
        {
            var (steam, manager) = Build();
            StageEverything(manager);
            steam.StoreSucceeds = false;

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Equal(1, steam.StoreCallCount);
            foreach (var id in new[] { "ACH_A", "ACH_B", "ACH_C" })
            {
                Assert.False(steam.AchievementState(id), $"{id} was left set in Steam.");
            }

            Assert.Equal(7, steam.IntegerStat("kills"));
            Assert.Equal(3, steam.IntegerStat("deaths"));
            Assert.False(manager.IsBusy);
        }

        /// <summary>
        /// The consequence the rollback exists to prevent: after a failed store the user fixes
        /// nothing, edits one unrelated statistic and stores again. That second store must
        /// commit that statistic only.
        /// </summary>
        [Fact]
        public async Task AFailedStoreLeavesNothingBehindForTheNextStoreToCommit()
        {
            var (steam, manager) = Build();
            StageEverything(manager);
            steam.StoreSucceeds = false;
            await manager.StoreCommand.ExecuteAsync(null);

            // Start over from what is on screen: nothing staged except one statistic.
            manager.LockAllCommand.Execute(null);
            Statistic(manager, "kills").ValueText = "7";
            Statistic(manager, "deaths").ValueText = "4";
            Assert.Equal(0, manager.ModifiedAchievementCount);

            steam.StoreSucceeds = true;
            await manager.StoreCommand.ExecuteAsync(null);

            Assert.False(steam.AchievementState("ACH_A"));
            Assert.False(steam.AchievementState("ACH_B"));
            Assert.False(steam.AchievementState("ACH_C"));
            Assert.Equal(7, steam.IntegerStat("kills"));
            Assert.Equal(4, steam.IntegerStat("deaths"));
        }

        [Fact]
        public async Task ASuccessfulStoreWritesNothingBack()
        {
            var (steam, manager) = Build();
            StageEverything(manager);

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.All(steam.AchievementWrites, write => Assert.True(write.Value));
            Assert.Equal(3, steam.AchievementWrites.Count);
            Assert.Equal(new[] { ("kills", 50d), ("deaths", 60d) }, steam.StatWrites);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public async Task AQueuedRunWhoseFirstStoreIsRefusedRollsBackThatItemsWrites()
        {
            var (steam, manager) = Build();
            StageEverything(manager);
            steam.StoreSucceeds = false;

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            // The first item carried the statistics; all of it was set, none of it committed.
            Assert.Equal(1, steam.StoreCallCount);
            Assert.False(steam.AchievementState("ACH_A"));
            Assert.Equal(7, steam.IntegerStat("kills"));
            Assert.Equal(3, steam.IntegerStat("deaths"));

            // Later items were never started.
            Assert.DoesNotContain(steam.AchievementWrites, write => write.Id != "ACH_A");
            Assert.Equal(3, manager.ModifiedAchievementCount);
        }

        [Fact]
        public async Task AQueuedRunWhoseStatisticIsRefusedRollsBackTheFirstItem()
        {
            var (steam, manager) = Build();
            StageEverything(manager);
            steam.RefusedStatIds.Add("deaths");

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            Assert.Equal(0, steam.StoreCallCount);
            Assert.False(steam.AchievementState("ACH_A"));
            Assert.Equal(7, steam.IntegerStat("kills"));
            Assert.False(manager.IsQueuedStoreRunning);
        }

        [Fact]
        public async Task AQueuedRunThatStopsLaterKeepsWhatItAlreadyStored()
        {
            var (steam, manager) = Build();
            StageEverything(manager);
            steam.RefusedAchievementIds.Add("ACH_C");

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            // ACH_A and ACH_B were each set and stored before ACH_C was refused; a stored item
            // is Steam's now and nothing is written back over it.
            Assert.Equal(2, steam.StoreCallCount);
            Assert.True(steam.AchievementState("ACH_A"));
            Assert.True(steam.AchievementState("ACH_B"));
            Assert.False(steam.AchievementState("ACH_C"));
            Assert.All(steam.AchievementWrites, write => Assert.True(write.Value));
        }

        /// <summary>
        /// Steam's own key-values reader takes the first of a repeated key. Admitting both put
        /// two rows on screen for what Steam treats as one achievement.
        /// </summary>
        [Fact]
        public void ARepeatedIdInTheSchemaIsLoadedOnceFromItsFirstDeclaration()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_DUP", false);
            steam.SeedInt("kills", 1);

            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition>
                {
                    new() { Id = "ACH_DUP", Name = "First" },
                    new() { Id = "ACH_DUP", Name = "Second" },
                },
                new List<StatDefinition>
                {
                    new IntegerStatDefinition { Id = "kills", DisplayName = "First kills", MaxValue = 10 },
                    new IntegerStatDefinition { Id = "kills", DisplayName = "Second kills", MaxValue = 10 },
                }));

            Assert.Equal("First", Assert.Single(manager.Achievements).Name);
            Assert.Equal("First kills", Assert.Single(manager.Statistics).DisplayName);
            Assert.Equal(1, manager.AchievementCount);
            Assert.Equal(1, manager.StatisticCount);
        }

        [Fact]
        public void ImportingAgainstASchemaWithARepeatedIdStagesInsteadOfThrowing()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_DUP", false);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition>
                {
                    new() { Id = "ACH_DUP", Name = "First" },
                    new() { Id = "ACH_DUP", Name = "Second" },
                },
                Array.Empty<StatDefinition>()));

            var applied = manager.TryApplySnapshot(new GameSnapshot
            {
                AppId = steam.AppId,
                Achievements = new List<AchievementSnapshotEntry> { new() { Id = "ACH_DUP", IsAchieved = true } },
            });

            Assert.True(applied);
            Assert.True(Assert.Single(manager.Achievements).IsUnlocked);
        }

        /// <summary>
        /// Import staged statistic values as invariant text ("12.5") for an editor that reads
        /// the current culture, so on an Italian system every fractional value came up invalid.
        /// </summary>
        [Theory]
        [InlineData("it-IT")]
        [InlineData("de-DE")]
        [InlineData("en-US")]
        public void AnImportedFractionalStatisticStagesCleanlyWhateverTheCurrentCulture(string culture)
        {
            using (new CultureScope(culture))
            {
                FakeStats steam = new() { InstallPath = null };
                steam.SeedFloat("distance", 1f);
                steam.SeedInt("kills", 3);
                AchievementManagerViewModel manager = new(steam, new FakeDialogService());
                manager.Load(new UserGameStatsSchema(
                    Array.Empty<AchievementDefinition>(),
                    new List<StatDefinition>
                    {
                        new FloatStatDefinition { Id = "distance", MinValue = 0f, MaxValue = 1000f },
                        new IntegerStatDefinition { Id = "kills", MinValue = 0, MaxValue = 100 },
                    }));

                manager.TryApplySnapshot(new GameSnapshot
                {
                    AppId = steam.AppId,
                    Statistics = new List<StatisticSnapshotEntry>
                    {
                        new() { Id = "distance", Value = 12.5 },
                        new() { Id = "kills", Value = 42 },
                    },
                });

                var distance = Assert.IsType<FloatStatViewModel>(Statistic(manager, "distance"));
                var kills = Assert.IsType<IntegerStatViewModel>(Statistic(manager, "kills"));
                Assert.False(distance.HasError, distance.ValidationError);
                Assert.False(kills.HasError, kills.ValidationError);
                Assert.Equal(12.5f, distance.Value);
                Assert.Equal(42, kills.Value);
                Assert.False(manager.HasValidationErrors);
                Assert.True(manager.StoreCommand.CanExecute(null));
            }
        }

        [Fact]
        public void AnImportedNonFiniteFloatIsStagedAsAnErrorRatherThanAValue()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedFloat("distance", 1f);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(
                Array.Empty<AchievementDefinition>(),
                new List<StatDefinition> { new FloatStatDefinition { Id = "distance", MinValue = float.MinValue, MaxValue = float.MaxValue } }));

            manager.TryApplySnapshot(new GameSnapshot
            {
                AppId = steam.AppId,
                Statistics = new List<StatisticSnapshotEntry> { new() { Id = "distance", Value = double.NaN } },
            });

            // Flagged, and not staged: there is nothing here for a store to send.
            Assert.True(manager.HasValidationErrors);
            Assert.False(manager.IsModified);
            Assert.False(manager.StoreCommand.CanExecute(null));
        }
    }
}
