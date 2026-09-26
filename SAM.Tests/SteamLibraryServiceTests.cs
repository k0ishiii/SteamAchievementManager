using System.Collections.Generic;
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
    }
}
