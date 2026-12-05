using System;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using SAM.Game;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// One manager window per game. Steam sends a store's verdict to every connection open on
    /// the game, so a second window would take the first one's verdicts for answers to its own
    /// stores (STEAM_INTEGRATION.md, ledger of 2026-12-04).
    /// </summary>
    /// <remarks>
    /// App ids far above any real one, so a manager open on this machine is never touched.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class GameInstanceGuardTests
    {
        [Fact]
        public void AGameCanBeClaimedByOneWindowAtATime()
        {
            const uint game = 4_000_000_101;
            const uint other = 4_000_000_102;

            using (var first = GameInstanceGuard.TryClaim(game))
            {
                Assert.NotNull(first);
                Assert.Null(GameInstanceGuard.TryClaim(game));

                using var unrelated = GameInstanceGuard.TryClaim(other);
                Assert.NotNull(unrelated);
            }

            // Free again once the window holding it has gone.
            using var again = GameInstanceGuard.TryClaim(game);
            Assert.NotNull(again);
        }

        [Fact]
        public async Task AGameItsHolderLetsGoOfWhileALaunchWaitsGoesToThatLaunch()
        {
            const uint game = 4_000_000_103;

            // Taken and let go on one thread, as a mutex belongs to the thread that took it.
            using var held = new ManualResetEventSlim();
            var holder = Task.Run(() =>
            {
                using var first = GameInstanceGuard.TryClaim(game);
                Assert.NotNull(first);
                held.Set();
                Thread.Sleep(500);
            });
            Assert.True(held.Wait(TimeSpan.FromSeconds(10)), "The first claim was never made.");

            // A manager closing, or failing before its window came up: the launch waiting on it
            // takes the game rather than giving up on a window that will never appear.
            using var second = GameInstanceGuard.ClaimOrFind(game, TimeSpan.FromSeconds(10), out var window);

            Assert.NotNull(second);
            Assert.Equal(IntPtr.Zero, window);
            await holder;
        }

        [Fact]
        public void ALaunchStopsWaitingWhenTheHolderNeverShowsAWindow()
        {
            const uint game = 4_000_000_104;
            using var first = GameInstanceGuard.TryClaim(game);
            Assert.NotNull(first);

            var clock = Stopwatch.StartNew();
            var second = GameInstanceGuard.ClaimOrFind(game, TimeSpan.FromMilliseconds(300), out var window);

            Assert.Null(second);
            Assert.Equal(IntPtr.Zero, window);
            Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(300), "It did not wait for the window.");
        }

        [Fact]
        public void AClaimThisProcessMayNotOpenCountsAsHeld()
        {
            const uint game = 4_000_000_105;

            // What a manager running as administrator presents to one that is not: a claim with
            // no access granted to this process.
            var security = new MutexSecurity();
            security.SetSecurityDescriptorSddlForm("D:");
            using var closed = MutexAcl.Create(false, GameInstanceGuard.MutexName(game), out var createdNew, security);
            Assert.True(createdNew);

            Assert.Null(GameInstanceGuard.TryClaim(game));
        }

        [Fact]
        public void ANameHeldBySomethingElseIsNeverTakenForAFreeGame()
        {
            const uint game = 4_000_000_106;
            using var squatter = new EventWaitHandle(false, EventResetMode.ManualReset, GameInstanceGuard.MutexName(game));

            // Thrown, for the shell to refuse the launch, rather than read as a free game and
            // opened without a claim.
            Assert.Throws<WaitHandleCannotBeOpenedException>(() => GameInstanceGuard.TryClaim(game));
            Assert.Throws<WaitHandleCannotBeOpenedException>(() => GameInstanceGuard.ClaimOrFind(game, TimeSpan.Zero, out _));
        }

        [Fact]
        public void TheClaimIsNamedPerGameAndPerLogonSession()
        {
            Assert.Equal(@"Local\SteamAchievementManager.Game.480", GameInstanceGuard.MutexName(480));
        }
    }

    [Collection(WpfCollection.Name)]
    [Trait(TestCategory.Name, TestCategory.UI)]
    public class GameInstanceWindowTests
    {
        private readonly WpfTestFixture _Fixture;

        public GameInstanceWindowTests(WpfTestFixture fixture)
        {
            this._Fixture = fixture;
        }

        [Fact]
        public void ATaggedWindowIsFoundByItsGameAndByNoOther()
        {
            const uint game = 4_000_000_201;

            this._Fixture.Invoke(() =>
            {
                Window window = new()
                {
                    Width = 200,
                    Height = 100,
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                try
                {
                    var handle = new WindowInteropHelper(window).Handle;
                    Assert.Equal(IntPtr.Zero, GameInstanceGuard.FindWindow(game));

                    GameInstanceGuard.Tag(handle, game);
                    Assert.Equal(handle, GameInstanceGuard.FindWindow(game));
                    Assert.Equal(IntPtr.Zero, GameInstanceGuard.FindWindow(game + 1));

                    GameInstanceGuard.Untag(handle);
                    Assert.Equal(IntPtr.Zero, GameInstanceGuard.FindWindow(game));
                }
                finally
                {
                    window.Close();
                }
            });
        }
    }
}
