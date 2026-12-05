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
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class AchievementManagerIntegrityTests
    {
        private static (FakeStats Steam, AchievementManagerViewModel Manager) Build(bool autoConfirmStore = true)
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = autoConfirmStore };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            steam.SeedAchievement("ACH_C", false);
            steam.SeedInt("kills", 7);
            steam.SeedInt("deaths", 3);

            AchievementManagerViewModel manager = new(steam, new FakeDialogService())
            {
                QueuedStoreDelayForTesting = TimeSpan.Zero,
            };
            manager.Load(Schema());
            return (steam, manager);
        }

        /// <summary>The definitions <see cref="Build"/> loads, for a test that reloads them.</summary>
        private static UserGameStatsSchema Schema() => new(
            new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha" },
                new() { Id = "ACH_B", Name = "Beta" },
                new() { Id = "ACH_C", Name = "Gamma" },
            },
            new List<StatDefinition>
            {
                new IntegerStatDefinition { Id = "kills", DisplayName = "Kills", MinValue = 0, MaxValue = 100 },
                new IntegerStatDefinition { Id = "deaths", DisplayName = "Deaths", MinValue = 0, MaxValue = 100 },
            });

        private static AchievementViewModel Achievement(AchievementManagerViewModel manager, string id) =>
            manager.Achievements.Single(a => a.Id == id);

        private static StatViewModel Statistic(AchievementManagerViewModel manager, string id) =>
            manager.Statistics.Single(s => s.Id == id);

        /// <summary>
        /// Waits for the reload that giving up on a store asks for. The error is raised just
        /// before it, so a test answering the reload as soon as it sees the error could answer
        /// first, and the request that followed would leave the screen waiting for good.
        /// </summary>
        private static void WaitForReloadRequest(AchievementManagerViewModel manager) =>
            Assert.True(
                System.Threading.SpinWait.SpinUntil(
                    () => manager.Status?.StartsWith("Retrieving stat information", StringComparison.Ordinal) == true,
                    TimeSpan.FromSeconds(10)),
                "The reload was never asked for.");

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
                manager.AllowStatEditing = true;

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
            manager.AllowStatEditing = true;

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

        // ============== edits made while a store is waiting for Steam's verdict ==============
        //
        // A store is dispatched, and nothing is settled until UserStatsStored arrives. The screen
        // stays usable in between -- a box can still be ticked, a value still typed (Ctrl+S in the
        // middle of typing is all it takes) -- so the verdict has to confirm what was sent, not
        // whatever the screen happens to hold by the time it lands.

        [Fact]
        public async Task AnAchievementChangedBackWhileItsStoreAwaitsSteamStaysPending()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            var alpha = Achievement(manager, "ACH_A");
            alpha.IsUnlocked = true;

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(steam.AchievementState("ACH_A"));

            // The user changes their mind before Steam has answered.
            alpha.IsUnlocked = false;
            steam.RaiseStatsStored(1);

            // Steam kept the unlock it was sent. The lock that followed was never sent, so it is
            // still a change waiting to be stored, not one already made.
            Assert.True(alpha.IsAchieved);
            Assert.False(alpha.IsUnlocked);
            Assert.True(alpha.IsModified);
            Assert.Equal(1, manager.ModifiedCount);
        }

        [Fact]
        public async Task AStatisticRetypedWhileItsStoreAwaitsSteamIsNotReportedAsStored()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            var kills = Statistic(manager, "kills");
            kills.ValueText = "50";

            await manager.StoreCommand.ExecuteAsync(null);
            kills.ValueText = "60";
            steam.RaiseStatsStored(1);

            Assert.Equal(50, steam.IntegerStat("kills"));
            Assert.Equal("50", kills.StoredValueText);
            Assert.Equal("60", kills.ValueText);
            Assert.True(kills.IsModified);
            Assert.True(manager.StoreCommand.CanExecute(null));
        }

        /// <summary>
        /// What the two tests above protect against, end to end: the value typed while the first
        /// store was in flight used to be marked as stored, which left nothing pending -- so the
        /// next store had nothing to send, and the value the screen showed as saved never was.
        /// </summary>
        [Fact]
        public async Task TheNextStoreSendsWhatWasTypedWhileTheLastOneAwaitedSteam()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            var kills = Statistic(manager, "kills");
            kills.ValueText = "50";
            await manager.StoreCommand.ExecuteAsync(null);
            kills.ValueText = "60";
            steam.RaiseStatsStored(1);

            await manager.StoreCommand.ExecuteAsync(null);
            steam.RaiseStatsStored(1);

            Assert.Equal(60, steam.IntegerStat("kills"));
            Assert.Equal("60", kills.StoredValueText);
            Assert.False(kills.IsModified);
            Assert.False(manager.IsModified);
        }

        [Fact]
        public async Task AnEditTypedWhileAStoreAwaitsSteamIsRecheckedAgainstTheValueSteamKept()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            steam.SeedInt("score", 0);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(
                Array.Empty<AchievementDefinition>(),
                new List<StatDefinition>
                {
                    new IntegerStatDefinition { Id = "score", MinValue = 0, MaxValue = 1000, MaxChange = 10 },
                }));
            var score = Statistic(manager, "score");

            score.ValueText = "10";
            await manager.StoreCommand.ExecuteAsync(null);

            // Twenty is too far from the zero Steam held when it was typed...
            score.ValueText = "20";
            Assert.True(score.HasError);

            // ...and exactly one permitted step from the ten Steam holds once the store is
            // confirmed, so the error that was true a moment ago no longer is.
            steam.RaiseStatsStored(1);

            Assert.False(score.HasError, score.ValidationError);
            Assert.True(score.IsModified);
            Assert.False(manager.HasValidationErrors);
        }

        /// <summary>
        /// Editing statistics asks for an acknowledgement that it can break games. An import used
        /// to stage them without it -- into editors that, unticked, could not even be changed
        /// back -- and the next store wrote them.
        /// </summary>
        [Fact]
        public async Task AnImportStagesNoStatisticsWhileStatisticEditingIsOff()
        {
            var (steam, manager) = Build();
            var warnings = new List<string>();
            manager.WarningRaised += warnings.Add;
            Assert.False(manager.AllowStatEditing);

            manager.TryApplySnapshot(new GameSnapshot
            {
                AppId = steam.AppId,
                Achievements = new List<AchievementSnapshotEntry> { new() { Id = "ACH_A", IsAchieved = true } },
                Statistics = new List<StatisticSnapshotEntry> { new() { Id = "kills", Value = 50 } },
            });

            Assert.True(Achievement(manager, "ACH_A").IsModified);
            Assert.False(Statistic(manager, "kills").IsModified);
            Assert.Contains(warnings, w => w.Contains("1 statistic(s) were left out") && w.Contains("I understand that editing statistics can break games"));

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.Empty(steam.StatWrites);
        }

        [Fact]
        public void AnImportOfOnlyStatisticsWhileEditingIsOffSaysWhyNothingWasStaged()
        {
            var (steam, manager) = Build();
            var infos = new List<string>();
            var warnings = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.WarningRaised += warnings.Add;

            manager.TryApplySnapshot(new GameSnapshot
            {
                AppId = steam.AppId,
                Statistics = new List<StatisticSnapshotEntry> { new() { Id = "kills", Value = 50 } },
            });

            // A warning, not a confirmation: it asks for something, and a confirmation closes on
            // its own before it may have been read.
            Assert.False(manager.IsModified);
            Assert.Empty(infos);
            Assert.StartsWith("Nothing was staged", Assert.Single(warnings));
        }

        /// <summary>
        /// A protected statistic is skipped, as a protected achievement is. Staging one used to
        /// put an error on an editor that cannot be used, and that error refused every store --
        /// including of everything else the snapshot staged -- until a reload cleared it.
        /// </summary>
        [Fact]
        public async Task AnImportSkipsAProtectedStatisticRatherThanBlockingEveryStore()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedInt("rank", 5);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService());
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition> { new() { Id = "ACH_A", Name = "Alpha" } },
                new List<StatDefinition> { new IntegerStatDefinition { Id = "rank", MinValue = 0, MaxValue = 100, Permission = 2 } }));
            manager.AllowStatEditing = true;

            manager.TryApplySnapshot(new GameSnapshot
            {
                AppId = steam.AppId,
                Achievements = new List<AchievementSnapshotEntry> { new() { Id = "ACH_A", IsAchieved = true } },
                Statistics = new List<StatisticSnapshotEntry> { new() { Id = "rank", Value = 7 } },
            });

            Assert.False(manager.HasValidationErrors);
            Assert.False(Statistic(manager, "rank").IsModified);
            Assert.True(manager.StoreCommand.CanExecute(null));

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(steam.AchievementState("ACH_A"));
            Assert.Equal(5, steam.IntegerStat("rank"));
        }

        // ============================ Steam's verdicts ============================

        /// <summary>
        /// Steam going away has to stop a queued run, not leave it sending its remaining items
        /// into a pipe that can no longer answer, and then signing off with a success message.
        /// </summary>
        [Fact]
        public async Task ADisconnectStopsAQueuedRunAndItSaysNothingWasStoredThatWasNot()
        {
            var (steam, manager) = Build();
            manager.QueuedStoreDelayForTesting = TimeSpan.FromHours(1);
            var infos = new List<string>();
            manager.InfoRaised += infos.Add;
            manager.UnlockAllCommand.Execute(null);

            // The first item goes through; the run parks in the pause before the second.
            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.StoreCallCount);

            steam.SimulateDisconnect();
            await run;

            Assert.Equal(1, steam.StoreCallCount);
            Assert.False(manager.IsQueuedStoreRunning);
            Assert.Empty(infos);
            Assert.True(Achievement(manager, "ACH_B").IsModified);
            Assert.True(Achievement(manager, "ACH_C").IsModified);
        }

        /// <summary>
        /// A verdict that never comes used to hold the screen busy -- every command disabled --
        /// for the rest of the session. It is given up on, said to be unconfirmed, and the edit
        /// stays pending.
        /// </summary>
        [Fact]
        public async Task AStoreSteamNeverAnswersIsGivenUpOnAndSaidToBeUnconfirmed()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromMilliseconds(50);
            var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
            manager.ErrorRaised += errors.Enqueue;
            Achievement(manager, "ACH_A").IsUnlocked = true;

            await manager.StoreCommand.ExecuteAsync(null);
            Assert.Contains("not confirmed", manager.DescribeUnsavedWork());

            Assert.True(
                System.Threading.SpinWait.SpinUntil(() => errors.IsEmpty == false, TimeSpan.FromSeconds(10)),
                "The unanswered store was never given up on.");
            Assert.Contains(errors, e => e.Contains("did not confirm"));
            Assert.Contains("not been stored", manager.DescribeUnsavedWork());
            Assert.True(Achievement(manager, "ACH_A").IsModified);

            // An answer that turns up after all is too late to settle anything.
            var infos = new List<string>();
            manager.InfoRaised += infos.Add;
            steam.RaiseStatsStored(1);
            Assert.Empty(infos);
            Assert.True(Achievement(manager, "ACH_A").IsModified);
        }

        /// <summary>
        /// The two error paths of a queued run used to be followed by its completion message,
        /// which replaced the error in the banner -- and then closed itself.
        /// </summary>
        [Fact]
        public async Task AQueuedRunThatFailsReportsTheFailureAndNoSuccessAfterIt()
        {
            var (steam, manager) = Build();
            manager.QueuedStoreDelayForTesting = TimeSpan.Zero;
            var messages = new List<(bool IsError, string Text)>();
            manager.ErrorRaised += message => messages.Add((true, message));
            manager.InfoRaised += message => messages.Add((false, message));
            Achievement(manager, "ACH_A").IsUnlocked = true;
            Achievement(manager, "ACH_C").IsUnlocked = true;
            steam.RefusedAchievementIds.Add("ACH_C");

            await manager.QueuedStoreCommand.ExecuteAsync(null);

            var (isError, text) = Assert.Single(messages);
            Assert.True(isError);
            Assert.Contains("stopping the queue", text);
            Assert.Contains("Stored 1 of 2 achievements before it stopped.", text);
        }

        /// <summary>
        /// Read while a store is waiting for its verdict, Steam's local copy already holds the
        /// values just sent. A reload in that window took them for stored -- so when Steam then
        /// refused the store, the reload after the refusal found nothing pending, and the edits
        /// were gone under a message saying they were still pending.
        /// </summary>
        [Fact]
        public async Task StatsDeliveredWhileAStoreAwaitsSteamAreReadOnlyOnceTheVerdictIsIn()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            Assert.StartsWith("Saving", manager.Status);

            // Steam redelivers stats before it has answered the store: held back, not read.
            steam.RaiseStatsReceived(1);
            Assert.StartsWith("Saving", manager.Status);
            Assert.True(Achievement(manager, "ACH_A").IsModified);

            // Read once the verdict is in. (No schema is on disk here, so reading it ends at
            // "Failed to load schema." -- which is how this can tell that it ran, and when.)
            steam.RaiseStatsStored(1);
            Assert.Equal("Failed to load schema.", manager.Status);
        }

        [Fact]
        public async Task StatsHeldBackForARefusedStoreGiveWayToTheReloadTheRefusalStarts()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            steam.RaiseStatsReceived(1);

            steam.RaiseStatsStored(8);

            // The refusal asks Steam afresh for what it holds now; the delivery held back from
            // before the refusal would only have shown the values Steam has since put back.
            Assert.StartsWith("Retrieving stat information", manager.Status);
            Assert.True(Achievement(manager, "ACH_A").IsModified);
        }

        /// <summary>
        /// The same for a queued run, which ends a refused item with a reload of its own. The
        /// delivery held back while the item waited used to run first, finish ahead of that
        /// reload, and report the screen idle before the reload had answered.
        /// </summary>
        [Fact]
        public async Task StatsHeldBackForARefusedQueuedItemGiveWayToTheReloadTheRunStarts()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromHours(1);
            Achievement(manager, "ACH_A").IsUnlocked = true;
            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.StoreCallCount);
            steam.RaiseStatsReceived(1);

            var statuses = new System.Collections.Concurrent.ConcurrentQueue<string>();
            manager.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AchievementManagerViewModel.Status))
                {
                    statuses.Enqueue(manager.Status);
                }
            };
            steam.RaiseStatsStored(8);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));

            // No schema is on disk here, so the held-back delivery, had it run, would have ended
            // at "Failed to load schema.".
            Assert.DoesNotContain("Failed to load schema.", statuses);
            Assert.StartsWith("Retrieving stat information", manager.Status);
            Assert.True(manager.IsBusy);
            Assert.True(Achievement(manager, "ACH_A").IsModified);
        }

        /// <summary>
        /// A queued run names each achievement it stores. A hidden one the user has not revealed
        /// is named there as the list names it, not by the name it hides.
        /// </summary>
        [Fact]
        public async Task AQueuedRunNamesAnUnrevealedHiddenAchievementAsHidden()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            steam.SeedAchievement("ACH_SECRET", false);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService())
            {
                QueuedStoreDelayForTesting = TimeSpan.Zero,
                StoreConfirmationTimeoutForTesting = TimeSpan.FromHours(1),
            };
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition> { new() { Id = "ACH_SECRET", Name = "The Twist Ending", IsHidden = true } },
                new List<StatDefinition>()));
            var secret = Achievement(manager, "ACH_SECRET");
            secret.IsUnlocked = true;
            Assert.Equal("Hidden Achievement", secret.DisplayName);

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.StoreCallCount);
            Assert.Equal("Storing 1 of 1: Hidden Achievement\u2026", manager.Status);

            steam.RaiseStatsStored(1);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));
        }

        /// <summary>
        /// A store given up on unanswered may still be answered. Steam answers in order, so that
        /// answer comes ahead of the next store's -- and taking it for the next store's reported
        /// "Stored" for a store Steam then refused.
        /// </summary>
        [Fact]
        public async Task ALateAnswerToAStoreGivenUpOnCannotSettleTheStoreAfterIt()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromMilliseconds(50);
            var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var infos = new System.Collections.Concurrent.ConcurrentQueue<string>();
            manager.ErrorRaised += errors.Enqueue;
            manager.InfoRaised += infos.Enqueue;

            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(
                System.Threading.SpinWait.SpinUntil(() => errors.IsEmpty == false, TimeSpan.FromSeconds(10)),
                "The unanswered store was never given up on.");
            WaitForReloadRequest(manager);

            // The reload the timeout asked for answers, and a second store goes out.
            manager.Load(Schema());
            Achievement(manager, "ACH_B").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(manager.IsBusy);

            // The first store's answer turns up at last. It is not the second store's.
            steam.RaiseStatsStored(1);
            Assert.True(Achievement(manager, "ACH_B").IsModified);
            Assert.True(manager.IsBusy);
            Assert.Empty(infos);

            // The second store's own answer is what settles it.
            steam.RaiseStatsStored(8);
            Assert.True(Achievement(manager, "ACH_B").IsModified);
            Assert.Contains(errors, e => e.Contains("rejected"));
        }

        /// <summary>
        /// ...but an answer that was lost outright must not go on swallowing every later store's
        /// answer for the rest of the session.
        /// </summary>
        [Fact]
        public async Task AnAnswerThatNeverComesStopsBeingWaitedForAfterAWhile()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromMilliseconds(50);
            manager.AbandonedVerdictLifetimeForTesting = TimeSpan.FromMilliseconds(100);
            var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
            manager.ErrorRaised += errors.Enqueue;

            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            Assert.True(System.Threading.SpinWait.SpinUntil(() => errors.IsEmpty == false, TimeSpan.FromSeconds(10)));
            WaitForReloadRequest(manager);
            manager.Load(Schema());

            // Past the lifetime of the given-up store's place in line.
            System.Threading.Thread.Sleep(250);

            Achievement(manager, "ACH_B").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            steam.RaiseStatsStored(1);

            Assert.False(Achievement(manager, "ACH_B").IsModified);
            Assert.False(manager.IsBusy);
        }

        /// <summary>
        /// Giving up on a store reloads Steam's values. A stats delivery held back while it was
        /// waiting used to run right after, finish first, and report the screen idle before the
        /// reload had answered.
        /// </summary>
        [Fact]
        public async Task GivingUpOnAStoreLeavesTheScreenWaitingForTheReloadItAskedFor()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromMilliseconds(50);
            var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
            manager.ErrorRaised += errors.Enqueue;
            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);
            steam.RaiseStatsReceived(1);

            Assert.True(System.Threading.SpinWait.SpinUntil(() => errors.IsEmpty == false, TimeSpan.FromSeconds(10)));
            WaitForReloadRequest(manager);

            // Time for a held-back delivery, wrongly run, to finish and report the screen idle.
            System.Threading.Thread.Sleep(200);

            Assert.StartsWith("Retrieving stat information", manager.Status);
            Assert.True(manager.IsBusy);
        }

        /// <summary>
        /// A queued run waits on each item's verdict. If a handler threw while that verdict was
        /// being applied -- the callback pump would swallow it -- the run was never told and
        /// held the screen busy for the rest of the session.
        /// </summary>
        [Fact]
        public async Task AQueuedRunIsToldItsVerdictEvenIfAHandlerThrowsWhileItIsApplied()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromHours(1);
            Achievement(manager, "ACH_A").IsUnlocked = true;
            Achievement(manager, "ACH_C").IsUnlocked = true;

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.StoreCallCount);

            var armed = true;
            manager.PropertyChanged += (_, _) =>
            {
                if (armed == true)
                {
                    armed = false;
                    throw new InvalidOperationException("a binding blew up");
                }
            };
            Assert.NotNull(Record.Exception(() => steam.RaiseStatsStored(1)));

            Assert.True(
                System.Threading.SpinWait.SpinUntil(() => steam.StoreCallCount == 2, TimeSpan.FromSeconds(10)),
                "The run never learned its first item was answered.");
            steam.RaiseStatsStored(1);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));
            Assert.False(manager.IsQueuedStoreRunning);
        }

        /// <summary>
        /// The run works through the changes pending when it started. One the user has put back
        /// in the meantime is not theirs to send any more; sending it anyway was a write nobody
        /// asked for, counted as stored.
        /// </summary>
        [Fact]
        public async Task AQueuedRunSkipsAChangeTheUserPutBackBeforeItsTurn()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromHours(1);
            var infos = new System.Collections.Concurrent.ConcurrentQueue<string>();
            manager.InfoRaised += infos.Enqueue;
            manager.UnlockAllCommand.Execute(null);

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.StoreCallCount);

            // Put back while the first item waits for its verdict, so before the run reaches it.
            Achievement(manager, "ACH_B").IsUnlocked = false;
            steam.RaiseStatsStored(1);
            Assert.True(
                System.Threading.SpinWait.SpinUntil(() => steam.StoreCallCount == 2, TimeSpan.FromSeconds(10)),
                "The run never went on to the next item.");
            steam.RaiseStatsStored(1);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));

            Assert.DoesNotContain(steam.AchievementWrites, write => write.Id == "ACH_B");
            Assert.Equal(2, steam.StoreCallCount);
            Assert.Contains("Stored 2 of 2 achievements.", infos);
        }

        /// <summary>
        /// An export carries every statistic, changed or not. Re-importing one with editing off
        /// used to warn that all of them had been "left out", though importing them would have
        /// changed nothing.
        /// </summary>
        [Fact]
        public void ReimportingAnUnchangedExportWithStatisticEditingOffLeavesNothingOut()
        {
            var (_, manager) = Build();
            var warnings = new List<string>();
            var infos = new List<string>();
            manager.WarningRaised += warnings.Add;
            manager.InfoRaised += infos.Add;

            manager.TryApplySnapshot(manager.BuildSnapshot());

            Assert.Empty(warnings);
            Assert.DoesNotContain(infos, i => i.Contains("left out"));
            Assert.False(manager.IsModified);
        }

        /// <summary>
        /// Reset all stats stores on its own, so Steam answers it too, and nothing counted that
        /// answer. Arriving after the reload, it settled the next store the user started.
        /// </summary>
        [Fact]
        public async Task TheAnswerToAResetCannotSettleTheStoreAfterIt()
        {
            FakeStats steam = new() { InstallPath = null, AutoConfirmStore = false };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", false);
            steam.SeedAchievement("ACH_C", false);
            steam.SeedInt("kills", 7);
            steam.SeedInt("deaths", 3);
            FakeDialogService dialogs = new();
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(true);
            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(Schema());
            var errors = new List<string>();
            var infos = new List<string>();
            manager.ErrorRaised += errors.Add;
            manager.InfoRaised += infos.Add;

            await manager.ResetAllCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.ResetCallCount);

            // The reload the reset asked for answers, and a store goes out.
            manager.Load(Schema());
            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);

            // The reset's own answer arrives first. It is not the store's.
            steam.RaiseStatsStored(1);
            Assert.True(Achievement(manager, "ACH_A").IsModified);
            Assert.Empty(infos);

            steam.RaiseStatsStored(8);
            Assert.Contains(errors, e => e.Contains("rejected"));
        }

        // ============================ the account behind a write ============================

        /// <summary>
        /// The account badge and every check before a write describe the account Steam was signed
        /// in to when the window opened. A write must not go to a different one.
        /// </summary>
        [Fact]
        public async Task AStoreIsNotSentOnceSteamIsSignedInToAnotherAccount()
        {
            var (steam, manager) = Build();
            var errors = new List<string>();
            manager.ErrorRaised += errors.Add;
            Achievement(manager, "ACH_A").IsUnlocked = true;
            steam.SignedInSteamId = 76561197960287931UL;

            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Empty(steam.AchievementWrites);
            Assert.Equal(0, steam.StoreCallCount);
            Assert.False(manager.IsSteamConnected);
            Assert.False(manager.StoreCommand.CanExecute(null));
            Assert.True(Achievement(manager, "ACH_A").IsModified);

            // Said once, by the offline banner and the status bar, not again as an error under it.
            Assert.Contains("different Steam account", manager.DisconnectedMessage);
            Assert.Equal(manager.DisconnectedMessage, manager.Status);
            Assert.Empty(errors);
        }

        /// <summary>
        /// Values Steam delivers after a switch are those of the account now signed in. Loading
        /// them showed that account's achievements under this window's account.
        /// </summary>
        [Fact]
        public void StatsDeliveredOnceSteamIsSignedInToAnotherAccountAreNotLoaded()
        {
            var (steam, manager) = Build();
            steam.SignedInSteamId = 76561197960287931UL;

            steam.RaiseStatsReceived(1);

            // Without the check this went on to read the schema, which with none on disk here
            // ends at "Failed to load schema.".
            Assert.False(manager.IsSteamConnected);
            Assert.Contains("different Steam account", manager.DisconnectedMessage);
            Assert.Equal(manager.DisconnectedMessage, manager.Status);
            Assert.False(manager.IsBusy);
        }

        [Fact]
        public async Task AGradualStoreStopsWhenSteamIsSignedInToAnotherAccount()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            manager.StoreConfirmationTimeoutForTesting = TimeSpan.FromHours(1);
            manager.UnlockAllCommand.Execute(null);

            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.Equal(1, steam.StoreCallCount);

            // Switched while the first item waits for its verdict, so before the run reaches the next.
            steam.SignedInSteamId = 76561197960287931UL;
            steam.RaiseStatsStored(1);
            Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))));

            Assert.Equal(1, steam.StoreCallCount);
            Assert.DoesNotContain(steam.AchievementWrites, write => write.Id != "ACH_A");
            Assert.False(manager.IsSteamConnected);
        }

        [Fact]
        public async Task AResetIsNotSentOnceSteamIsSignedInToAnotherAccount()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            FakeDialogService dialogs = new();
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(true);
            dialogs.Answers.Enqueue(true);
            AchievementManagerViewModel manager = new(steam, dialogs);
            manager.Load(new UserGameStatsSchema(
                new List<AchievementDefinition> { new() { Id = "ACH_A", Name = "Alpha" } },
                Array.Empty<StatDefinition>()));
            steam.SignedInSteamId = 76561197960287931UL;

            await manager.ResetAllCommand.ExecuteAsync(null);

            Assert.Equal(0, steam.ResetCallCount);
        }

        // ============================ what closing would lose ============================

        [Fact]
        public void ClosingWithNothingStagedLosesNothing()
        {
            var (_, manager) = Build();

            Assert.Null(manager.DescribeUnsavedWork());
        }

        [Fact]
        public void ClosingWithAStagedEditSaysItHasNotBeenStored()
        {
            var (_, manager) = Build();
            Achievement(manager, "ACH_A").IsUnlocked = true;

            Assert.Contains("not been stored", manager.DescribeUnsavedWork());
        }

        /// <summary>
        /// The store has already gone to Steam; saying the changes "have not been stored" would
        /// be wrong in the likely case, and saying nothing would be wrong in the other.
        /// </summary>
        [Fact]
        public async Task ClosingWhileAStoreAwaitsSteamSaysItIsUnconfirmedNotUnstored()
        {
            var (steam, manager) = Build(autoConfirmStore: false);
            Achievement(manager, "ACH_A").IsUnlocked = true;
            await manager.StoreCommand.ExecuteAsync(null);

            Assert.Contains("not confirmed", manager.DescribeUnsavedWork());

            steam.RaiseStatsStored(1);
            Assert.Null(manager.DescribeUnsavedWork());
        }

        [Fact]
        public async Task ClosingDuringAGradualStoreSaysWhatClosingWillStop()
        {
            var (_, manager) = Build();
            manager.QueuedStoreDelayForTesting = TimeSpan.FromHours(1);
            manager.UnlockAllCommand.Execute(null);

            // Runs the first item, then parks in the pause before the second.
            var run = manager.QueuedStoreCommand.ExecuteAsync(null);
            Assert.True(manager.IsQueuedStoreRunning);

            Assert.Contains("gradual store is still running", manager.DescribeUnsavedWork());

            manager.CancelQueuedStoreCommand.Execute(null);
            await run;
            Assert.Contains("not been stored", manager.DescribeUnsavedWork());
        }
    }
}
