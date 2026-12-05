using System;
using System.Runtime.InteropServices;
using SAM.API;
using SAM.API.Wrappers;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The interop layer's own contracts, exercised without Steam: the install path it will
    /// accept, the memory layout of a callback it reads, what it makes of an interface Steam
    /// declines to provide, and how it marshals the function pointers it is handed.
    /// </summary>
    /// <remarks>
    /// Nothing here loads steamclient.dll, opens a pipe, or calls through a native pointer.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class SteamInteropTests
    {
        [Theory]
        [InlineData(@"C:\Program Files (x86)\Steam")]
        [InlineData(@"D:\Games\Steam\")]
        [InlineData("c:/program files (x86)/steam")]
        [InlineData(@"\\server\share\Steam")]
        public void AFullyQualifiedInstallPathIsAccepted(string path)
        {
            Assert.Equal(path, Steam.NormalizeInstallPath(path));
        }

        /// <summary>
        /// Everything downstream composes this into a file to load -- steamclient.dll first of
        /// all -- so a relative value would be resolved against the current working directory.
        /// </summary>
        [Theory]
        [InlineData("Steam")]
        [InlineData(@"Games\Steam")]
        [InlineData(@"C:Steam")]
        [InlineData(@"\Steam")]
        [InlineData("")]
        [InlineData("   ")]
        public void ARelativeOrEmptyInstallPathIsRefused(string path)
        {
            Assert.Null(Steam.NormalizeInstallPath(path));
        }

        /// <summary>
        /// A registry value of any other type is not a path at all. The direct cast this used to
        /// be threw InvalidCastException straight out of application startup.
        /// </summary>
        [Fact]
        public void ARegistryValueThatIsNotAStringIsRefusedRatherThanThrown()
        {
            Assert.Null(Steam.NormalizeInstallPath(null));
            Assert.Null(Steam.NormalizeInstallPath(42));
            Assert.Null(Steam.NormalizeInstallPath(new byte[] { 1, 2, 3 }));
            Assert.Null(Steam.NormalizeInstallPath(new[] { @"C:\Steam" }));
        }

        /// <summary>
        /// Steam declares its callback structures under #pragma pack(push, 8) on Windows, but the
        /// steam id is a CSteamID, which steamclientpublic.h declares under pack(push, 1): it is
        /// 1-aligned, so it follows the 32-bit result at offset 12, and the leading uint64 pads
        /// the whole structure to 24. 8.2.0 put the id at 16, which no code read, so no test of
        /// behaviour could notice; this pins the layout itself.
        /// </summary>
        [Fact]
        public void UserStatsReceivedMatchesSteamsWindowsLayout()
        {
            Assert.Equal(24, Marshal.SizeOf<SAM.API.Types.UserStatsReceived>());
            Assert.Equal(0, (int)Marshal.OffsetOf<SAM.API.Types.UserStatsReceived>(nameof(SAM.API.Types.UserStatsReceived.GameId)));
            Assert.Equal(8, (int)Marshal.OffsetOf<SAM.API.Types.UserStatsReceived>(nameof(SAM.API.Types.UserStatsReceived.Result)));
            Assert.Equal(12, (int)Marshal.OffsetOf<SAM.API.Types.UserStatsReceived>(nameof(SAM.API.Types.UserStatsReceived.SteamIdUser)));
        }

        [Fact]
        public void UserStatsReceivedIsReadFromANativeBufferLaidOutTheWaySteamLaysItOut()
        {
            var buffer = Marshal.AllocHGlobal(24);
            try
            {
                // Poison the padding, so a field read from the wrong offset cannot come out right
                // by accident.
                for (var i = 0; i < 24; i++)
                {
                    Marshal.WriteByte(buffer, i, 0xCC);
                }

                // The tail padding (bytes 20 to 23) stays poisoned.
                Marshal.WriteInt64(buffer, 0, 480);
                Marshal.WriteInt32(buffer, 8, 1);
                Marshal.WriteInt64(buffer, 12, 76561197960287930L);

                var value = Marshal.PtrToStructure<SAM.API.Types.UserStatsReceived>(buffer);

                Assert.Equal(480UL, value.GameId);
                Assert.Equal(1, value.Result);
                Assert.Equal(76561197960287930UL, value.SteamIdUser);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        [Fact]
        public void UserStatsStoredKeepsItsFieldsWhereSteamPutsThem()
        {
            Assert.Equal(0, (int)Marshal.OffsetOf<SAM.API.Types.UserStatsStored>(nameof(SAM.API.Types.UserStatsStored.GameId)));
            Assert.Equal(8, (int)Marshal.OffsetOf<SAM.API.Types.UserStatsStored>(nameof(SAM.API.Types.UserStatsStored.Result)));
        }

        [Fact]
        public void BindingAWrapperToANullInterfaceIsRefusedWithAMeaningfulError()
        {
            var wrapper = new SteamUser012();

            var error = Assert.Throws<ArgumentException>(() => wrapper.SetupFunctions(IntPtr.Zero));
            Assert.Equal("objectAddress", error.ParamName);
        }

        /// <summary>
        /// A block of unmanaged memory laid out like a C++ object: its first word points at a
        /// vtable of the given number of empty slots. Enough for a wrapper to bind to; nothing
        /// in it is ever called.
        /// </summary>
        private sealed class FakeNativeObject : IDisposable
        {
            private readonly IntPtr _VirtualTable;

            public FakeNativeObject(int slotCount)
            {
                this._VirtualTable = Marshal.AllocHGlobal(IntPtr.Size * slotCount);
                for (var i = 0; i < slotCount; i++)
                {
                    Marshal.WriteIntPtr(this._VirtualTable, i * IntPtr.Size, IntPtr.Zero);
                }

                this.Address = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(this.Address, this._VirtualTable);
            }

            public IntPtr Address { get; }

            public void Dispose()
            {
                Marshal.FreeHGlobal(this.Address);
                Marshal.FreeHGlobal(this._VirtualTable);
            }
        }

        /// <summary>
        /// Steam answers an interface version it does not provide with a null pointer. Binding a
        /// wrapper to it anyway used to surface as a NullReferenceException from inside
        /// marshalling -- one the shells' startup did not expect, which left the process running
        /// with no window.
        /// </summary>
        [Fact]
        public void AnInterfaceSteamDoesNotProvideComesBackAsNullRatherThanAWrapperAroundNothing()
        {
            Assert.Null(SteamClient018.Wrap<SteamUser012>(IntPtr.Zero));
            Assert.Null(SteamClient018.Wrap<SteamUserStats013>(IntPtr.Zero));
            Assert.Null(SteamClient018.Wrap<SteamUtils005>(IntPtr.Zero));
            Assert.Null(SteamClient018.Wrap<SteamApps001>(IntPtr.Zero));
            Assert.Null(SteamClient018.Wrap<SteamApps008>(IntPtr.Zero));
        }

        [Fact]
        public void AnInterfaceSteamDoesProvideIsBoundToAWrapper()
        {
            // ISteamUserStats013 declares 44 vtable slots.
            using var userStats = new FakeNativeObject(44);

            var bound = SteamClient018.Wrap<SteamUserStats013>(userStats.Address);

            Assert.NotNull(bound);
        }

        /// <summary>
        /// The client turns a missing interface into the same typed failure every other
        /// initialisation step reports, which is what lets the shells explain it instead of
        /// meeting a NullReferenceException on the first call through it.
        /// </summary>
        [Fact]
        public void AMissingInterfaceIsATypedInitialisationFailure()
        {
            var error = Assert.Throws<ClientInitializeException>(
                () => Client.RequireInterface<SteamUser012>(null, "ISteamUser012"));

            Assert.Equal(ClientInitializeFailure.GetInterface, error.Failure);
            Assert.Contains("ISteamUser012", error.Message);
        }

        [Fact]
        public void APresentInterfaceIsPassedThroughUntouched()
        {
            var wrapper = new SteamUser012();

            Assert.Same(wrapper, Client.RequireInterface(wrapper, "ISteamUser012"));
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint TickCountAsUnsigned();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int TickCountAsSigned();

        [StructLayout(LayoutKind.Sequential)]
        private struct NoFunctions
        {
            public IntPtr Unused;
        }

        /// <summary>Exposes the wrapper's delegate cache, which is otherwise protected.</summary>
        private sealed class ProbeWrapper : NativeWrapper<NoFunctions>
        {
            public TDelegate Get<TDelegate>(IntPtr pointer)
                where TDelegate : class
            {
                return this.GetFunction<TDelegate>(pointer);
            }
        }

        /// <summary>
        /// The wrapper caches the delegate it marshals for each function pointer. Keyed by the
        /// pointer alone, a second signature asked of the same function -- what two vtable slots
        /// sharing one implementation look like, which identical-code folding produces for small
        /// stubs -- was handed the first signature's delegate, and the cast to the one it asked
        /// for threw. A real native export stands in for such a function; it is never called.
        /// </summary>
        [Fact]
        public void OneFunctionPointerAskedForWithTwoSignaturesGetsADelegateForEach()
        {
            var kernel32 = NativeLibrary.Load("kernel32.dll");
            var pointer = NativeLibrary.GetExport(kernel32, "GetTickCount");
            var probe = new ProbeWrapper();

            var unsigned = probe.Get<TickCountAsUnsigned>(pointer);
            var signed = probe.Get<TickCountAsSigned>(pointer);

            Assert.IsType<TickCountAsUnsigned>(unsigned);
            Assert.IsType<TickCountAsSigned>(signed);

            // And each is still cached: asking again marshals nothing new.
            Assert.Same(unsigned, probe.Get<TickCountAsUnsigned>(pointer));
            Assert.Same(signed, probe.Get<TickCountAsSigned>(pointer));
        }
    }
}
