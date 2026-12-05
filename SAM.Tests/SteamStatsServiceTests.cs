using System;
using System.Collections.Generic;
using System.Reflection;
using SAM.API;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// <see cref="SteamStatsService"/> wraps a live <see cref="Client"/>, so these construct
    /// one without ever calling <see cref="Client.Initialize"/> -- everything exercised here
    /// (registering a callback, wiring an event, reflecting into a private handler) works
    /// against an uninitialised client with no real Steam pipe behind it.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class SteamStatsServiceTests
    {
        private static void RaiseUserStatsReceived(SteamStatsService service, ulong gameId, int result, ulong steamIdUser = 0)
        {
            var method = typeof(SteamStatsService).GetMethod("OnUserStatsReceived", BindingFlags.NonPublic | BindingFlags.Instance);
            var param = new SAM.API.Types.UserStatsReceived
            {
                GameId = gameId,
                Result = result,
                SteamIdUser = steamIdUser,
            };
            method.Invoke(service, new object[] { param });
        }

        [Fact]
        public void UserStatsReceivedForThisAppIsForwarded()
        {
            using Client client = new();
            using SteamStatsService service = new(client, 480);

            var seen = new List<int>();
            service.UserStatsReceived += seen.Add;

            RaiseUserStatsReceived(service, gameId: 480, result: 1);

            Assert.Equal(new[] { 1 }, seen);
        }

        [Fact]
        public void UserStatsReceivedForADifferentAppIsIgnored()
        {
            using Client client = new();
            using SteamStatsService service = new(client, 480);

            var seen = new List<int>();
            service.UserStatsReceived += seen.Add;

            // The pipe is shared with every other app Steam is running; a game launched
            // alongside SAM asking Steam for its own stats must not be mistaken for a reply
            // to this service's own request.
            RaiseUserStatsReceived(service, gameId: 730, result: 1);

            Assert.Empty(seen);
        }

        [Fact]
        public void UserStatsReceivedAfterDisposeIsIgnored()
        {
            using Client client = new();
            SteamStatsService service = new(client, 480);
            service.Dispose();

            var seen = new List<int>();
            service.UserStatsReceived += seen.Add;

            RaiseUserStatsReceived(service, gameId: 480, result: 1);

            Assert.Empty(seen);
        }

        /// <summary>
        /// The constructor already tolerates a client that never completed Initialize, reading
        /// the SteamID through a null-conditional and saying so in a comment. This was the one
        /// outbound member that did not, and would have thrown instead of reporting that the
        /// request could not be formed.
        /// </summary>
        [Fact]
        public void RequestUserStatsWithoutASteamUserFailsRatherThanThrowing()
        {
            using Client client = new();
            using SteamStatsService service = new(client, 480);

            Assert.False(service.RequestUserStats());
        }

        /// <summary>
        /// The tripwire the disposal test below depends on. With no initialised client behind
        /// it, every Steam interface on this service is null, so an outbound call that is not
        /// short-circuited dereferences null instead of returning. If this ever stops throwing,
        /// <see cref="NoOutboundCallReachesTheSteamInterfacesAfterDispose"/> would start passing
        /// for the wrong reason.
        /// </summary>
        [Fact]
        public void BeforeDisposeAnOutboundCallDoesReachTheSteamInterfaces()
        {
            using Client client = new();
            using SteamStatsService service = new(client, 480);

            Assert.Throws<NullReferenceException>(() => service.StoreStats());
        }

        /// <summary>
        /// Disposal is a runtime boundary in both directions, not only for incoming callbacks:
        /// once <see cref="SteamStatsService.Dispose"/> has run, the owning client is about to
        /// release the pipe and the user, so no outbound call may reach the interfaces obtained
        /// from it. Returning a failure value rather than throwing is deliberate -- these run
        /// during shutdown, where an exception would surface as an error the user cannot act on.
        /// </summary>
        [Fact]
        public void NoOutboundCallReachesTheSteamInterfacesAfterDispose()
        {
            using Client client = new();
            SteamStatsService service = new(client, 480);
            service.Dispose();

            // Writes.
            Assert.False(service.RequestUserStats());
            Assert.False(service.SetAchievement("ACH_A", true));
            Assert.False(service.SetIntegerStat("kills", 1));
            Assert.False(service.SetFloatStat("ratio", 1.0f));
            Assert.False(service.StoreStats());
            Assert.False(service.ResetAllStats(true));

            // Reads, including their out parameters.
            Assert.False(service.TryGetAchievement("ACH_A", out var isAchieved, out var unlockTime));
            Assert.False(isAchieved);
            Assert.Null(unlockTime);

            Assert.False(service.TryGetIntegerStat("kills", out var integerValue));
            Assert.Equal(0, integerValue);

            Assert.False(service.TryGetFloatStat("ratio", out var floatValue));
            Assert.Equal(0.0f, floatValue);

            Assert.False(service.TryGetGlobalAchievementPercentage("ACH_A", out var percentage));
            Assert.Equal(0.0d, percentage);

            // Void paths have no return to assert on; reaching the pipe would throw, so
            // completing at all is the assertion.
            service.RequestGlobalAchievementPercentages();
            service.RunCallbacks();

            // Metadata reads go through the same interfaces and are guarded alongside them.
            Assert.Null(service.AppName);
            Assert.Null(service.CurrentLanguage);
            Assert.False(service.IsConnected);
        }
    }
}
