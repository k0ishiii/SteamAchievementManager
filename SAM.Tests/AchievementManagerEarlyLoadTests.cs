using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SAM.Core.Steam.Schema;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Testers found the achievement window slower to fill than before. The stats were asked for only
    /// once the window existed, their answer waited for the callback timer's first tick, and the
    /// rarity was first looked for one poll interval after the list arrived. Now the stats and the
    /// rarity are asked for before the window is built, the first pump runs as it appears, and the
    /// rarity is looked for at once. None of that may ask Steam for anything twice.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class AchievementManagerEarlyLoadTests
    {
        private static (FakeStats Steam, AchievementManagerViewModel Manager) Build()
        {
            FakeStats steam = new() { InstallPath = null };
            steam.SeedAchievement("ACH_A", false);
            steam.SeedAchievement("ACH_B", true, new DateTime(2024, 1, 1));
            steam.SeedGlobalPercentage("ACH_A", 35.4);
            steam.SeedGlobalPercentage("ACH_B", 1.4);
            AchievementManagerViewModel manager = new(steam, new FakeDialogService())
            {
                // Long enough that only the first, immediate look can find the rarity in a test.
                RarityPollIntervalForTesting = TimeSpan.FromHours(1),
            };
            return (steam, manager);
        }

        private static UserGameStatsSchema Schema() => new(
            new List<AchievementDefinition>
            {
                new() { Id = "ACH_A", Name = "Alpha" },
                new() { Id = "ACH_B", Name = "Beta" },
            },
            new List<StatDefinition>());

        [Fact]
        public void TheStatsAreAskedForOnceWhetherTheApplicationOrTheWindowAsksFirst()
        {
            var (steam, manager) = Build();

            manager.BeginLoad();
            manager.EnsureLoadStarted();

            Assert.Equal(1, steam.RequestUserStatsCallCount);
            Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);
            Assert.Equal("Retrieving stat information\u2026", manager.Status);
            manager.Shutdown();
        }

        [Fact]
        public void TheWindowStartsTheLoadWhenNothingElseDid()
        {
            var (steam, manager) = Build();

            manager.EnsureLoadStarted();

            Assert.Equal(1, steam.RequestUserStatsCallCount);
            manager.Shutdown();
        }

        /// <summary>
        /// A request made before the window exists has nowhere to report failing. It is made again
        /// once the window is there, which then shows the error if it fails again.
        /// </summary>
        [Fact]
        public void ARequestSteamWouldNotTakeIsMadeAgainOnceTheWindowIsThere()
        {
            var (steam, manager) = Build();
            steam.RequestUserStatsSucceeds = false;

            manager.BeginLoad();
            Assert.Equal("Failed to request stats.", manager.Status);
            Assert.Equal(0, steam.RequestGlobalAchievementPercentagesCallCount);

            List<string> errors = new();
            manager.ErrorRaised += errors.Add;
            manager.EnsureLoadStarted();
            Assert.Equal(2, steam.RequestUserStatsCallCount);
            Assert.Equal(new[] { "Failed to request stats from Steam." }, errors);

            steam.RequestUserStatsSucceeds = true;
            manager.EnsureLoadStarted();
            Assert.Equal(3, steam.RequestUserStatsCallCount);
            Assert.Equal("Retrieving stat information\u2026", manager.Status);
            Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);
            manager.Shutdown();
        }

        [Fact]
        public void RarityAskedForWithTheStatsIsShownAsSoonAsTheListArrives()
        {
            var (steam, manager) = Build();
            manager.BeginLoad();

            manager.Load(Schema());

            Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);
            Assert.Equal(35.4, manager.Achievements.Single(a => a.Id == "ACH_A").RarityPercentage);
            Assert.Equal(1.4, manager.Achievements.Single(a => a.Id == "ACH_B").RarityPercentage);
            manager.Shutdown();
        }

        [Fact]
        public void AReloadOfAListThatHasEveryRarityAsksForNoneAgain()
        {
            var (steam, manager) = Build();
            manager.BeginLoad();
            manager.Load(Schema());

            manager.BeginLoad();
            manager.Load(Schema());

            Assert.Equal(2, steam.RequestUserStatsCallCount);
            Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);
            manager.Shutdown();
        }

        [Fact]
        public void RarityStillMissingIsAskedForAgainOnTheNextLoadAndOnlyOnce()
        {
            var (steam, manager) = Build();
            steam.GlobalPercentagesAvailable = false;
            manager.BeginLoad();
            manager.Load(Schema());
            Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);
            Assert.Null(manager.Achievements[0].RarityPercentage);

            manager.BeginLoad();
            manager.Load(Schema());

            Assert.Equal(2, steam.RequestGlobalAchievementPercentagesCallCount);
            manager.Shutdown();
        }

        /// <summary>A list loaded without the early request still asks for its rarity itself.</summary>
        [Fact]
        public void AListLoadedWithoutTheEarlyRequestStillAsksForItsRarity()
        {
            var (steam, manager) = Build();

            manager.Load(Schema());

            Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);
            Assert.Equal(35.4, manager.Achievements.Single(a => a.Id == "ACH_A").RarityPercentage);
            manager.Shutdown();
        }
    }

    /// <summary>The achievement window, opened the way the application opens it: after the load has begun.</summary>
    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class AchievementWindowEarlyLoadTests
    {
        private readonly WpfTestFixture _Fixture;

        public AchievementWindowEarlyLoadTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        [Fact]
        public void TheWindowDoesNotAskForTheStatsAgainAndPumpsTheAnswerAsItAppears()
        {
            this._Fixture.Invoke(() =>
            {
                FakeStats steam = new() { InstallPath = null };
                AchievementManagerViewModel manager = new(steam, new FakeDialogService());
                manager.BeginLoad();

                var window = new SAM.Game.MainWindow(manager)
                {
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                try
                {
                    // Show runs no dispatcher frame, so the callback timer cannot have ticked yet:
                    // this pump is the one made as the window appears.
                    Assert.Equal(1, steam.RunCallbacksCount);
                    Assert.Equal(1, steam.RequestUserStatsCallCount);
                    Assert.Equal(1, steam.RequestGlobalAchievementPercentagesCallCount);

                    WpfTestFixture.Pump();
                    Assert.Equal(1, steam.RequestUserStatsCallCount);
                }
                finally
                {
                    window.Close();
                    WpfTestFixture.Pump();
                }
            });
        }
    }
}
