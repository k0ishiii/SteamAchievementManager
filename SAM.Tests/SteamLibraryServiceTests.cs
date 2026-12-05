using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SAM.API;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// <see cref="SteamLibraryService"/> against a <see cref="Client"/> that was never
    /// initialised -- no Steam, no pipe -- which is also exactly what makes a call that reaches
    /// through to the interfaces visible: every one of them is still null.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class SteamLibraryServiceTests
    {
        /// <summary>
        /// Disposal has to stop the calls going out, not only the callbacks coming back -- the
        /// stats service has done both since 8.0.0, and this one now matches it. Each of these
        /// used to reach straight through to a Steam interface after its window had closed.
        /// </summary>
        [Fact]
        public void AfterDisposalNoMemberReachesThroughToSteam()
        {
            using Client client = new();
            SteamLibraryService service = new(client);

            service.Dispose();

            Assert.False(service.OwnsApp(480));
            Assert.Null(service.GetAppName(480));
            Assert.Null(service.GetCapsuleUrl(480));
            Assert.Null(service.CurrentLanguage);
            Assert.False(service.IsConnected);
            service.RunCallbacks();
        }

        [Fact]
        public void DisposalUnhooksFromTheClient()
        {
            using Client client = new();
            SteamLibraryService service = new(client);
            var disconnects = new List<bool>();
            service.Disconnected += () => disconnects.Add(true);

            service.Dispose();
            service.Dispose();

            // Nothing is left subscribed on the client for a closed window to be reached by.
            var raise = typeof(Client).GetField("Disconnected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.Null(raise.GetValue(client));
            Assert.Empty(disconnects);
        }

        /// <summary>
        /// Steam's notification carries the app id and then two one-byte flags about where the
        /// change came from. They used to be read as a single four-byte "result" -- both flags
        /// and two bytes of padding -- and the notification was dropped whenever that came out
        /// zero, so a name or capsule Steam filled in late could go unshown for good.
        /// </summary>
        [Fact]
        public void AnAppDataNotificationIsPassedOnWhateverFollowsTheAppId()
        {
            using Client client = new();
            using SteamLibraryService service = new(client);
            var changed = new List<uint>();
            service.AppDataChanged += changed.Add;

            var callbacks = (List<ICallback>)typeof(Client)
                .GetField("_Callbacks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(client);
            var callback = Assert.Single(callbacks.OfType<SAM.API.Callbacks.AppDataChanged>());

            var buffer = Marshal.AllocHGlobal(8);
            try
            {
                // App 480; both flags, and the padding after them, zero.
                Marshal.WriteInt64(buffer, 0, 0);
                Marshal.WriteInt32(buffer, 0, 480);
                callback.Run(buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            Assert.Equal(new uint[] { 480 }, changed);
        }
    }
}
