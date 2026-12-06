using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SAM.API;
using SAM.API.Interfaces;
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

        /// <summary>
        /// <c>PersonaStateChange_t</c> (callback 304) is a uint64 SteamID and an int of change flags under
        /// pack 8: the id at 0, the flags at 8, padded to 16 (Steamworks SDK 1.61, <c>isteamfriends.h</c>).
        /// Read through the callback class itself, so the id, the struct and the marshalling are one test.
        /// </summary>
        [Fact]
        public void APersonaStateChangeIsReadFromTheBufferSteamLaysOut()
        {
            Assert.Equal(16, Marshal.SizeOf<SAM.API.Types.PersonaStateChange>());

            var buffer = Marshal.AllocHGlobal(16);
            try
            {
                for (var i = 0; i < 16; i++)
                {
                    Marshal.WriteByte(buffer, i, 0xCC);
                }

                Marshal.WriteInt64(buffer, 0, 76561197960287930L);
                Marshal.WriteInt32(buffer, 8, 0x0041);

                SAM.API.Types.PersonaStateChange seen = default;
                var callback = new SAM.API.Callbacks.PersonaStateChange();
                callback.OnRun += value => seen = value;
                callback.Run(buffer);

                Assert.Equal(304, callback.Id);
                Assert.False(callback.IsServer);
                Assert.Equal(76561197960287930UL, seen.SteamId);
                Assert.Equal(0x0041, seen.ChangeFlags);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// <c>AvatarImageLoaded_t</c> (callback 334) is a CSteamID, packed to 1, then three int32s: the
        /// image handle, width and height at 8, 12 and 16, 20 bytes in all. Width and height differ here so
        /// that swapping them cannot pass.
        /// </summary>
        [Fact]
        public void AnAvatarImageLoadedIsReadFromTheBufferSteamLaysOut()
        {
            Assert.Equal(20, Marshal.SizeOf<SAM.API.Types.AvatarImageLoaded>());

            var buffer = Marshal.AllocHGlobal(20);
            try
            {
                for (var i = 0; i < 20; i++)
                {
                    Marshal.WriteByte(buffer, i, 0xCC);
                }

                Marshal.WriteInt64(buffer, 0, 76561197960287930L);
                Marshal.WriteInt32(buffer, 8, 7);
                Marshal.WriteInt32(buffer, 12, 64);
                Marshal.WriteInt32(buffer, 16, 32);

                SAM.API.Types.AvatarImageLoaded seen = default;
                var callback = new SAM.API.Callbacks.AvatarImageLoaded();
                callback.OnRun += value => seen = value;
                callback.Run(buffer);

                Assert.Equal(334, callback.Id);
                Assert.False(callback.IsServer);
                Assert.Equal(76561197960287930UL, seen.SteamId);
                Assert.Equal(7, seen.Image);
                Assert.Equal(64, seen.Width);
                Assert.Equal(32, seen.Height);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// SAM calls two of SteamFriends017's 80 slots. Steamworks SDK 1.61 declares GetPersonaName first
        /// and the avatar reads 35th to 37th; one slot off would ask Steam for a different function.
        /// </summary>
        [Fact]
        public void TheFriendsInterfaceKeepsTheSlotsSamCallsWhereSteamPutsThem()
        {
            Assert.Equal(80 * IntPtr.Size, Marshal.SizeOf<ISteamFriends017>());
            Assert.Equal(0, (int)Marshal.OffsetOf<ISteamFriends017>(nameof(ISteamFriends017.GetPersonaName)));
            Assert.Equal(34 * IntPtr.Size, (int)Marshal.OffsetOf<ISteamFriends017>(nameof(ISteamFriends017.GetSmallFriendAvatar)));
            Assert.Equal(35 * IntPtr.Size, (int)Marshal.OffsetOf<ISteamFriends017>(nameof(ISteamFriends017.GetMediumFriendAvatar)));
            Assert.Equal(36 * IntPtr.Size, (int)Marshal.OffsetOf<ISteamFriends017>(nameof(ISteamFriends017.GetLargeFriendAvatar)));
        }

        /// <summary>What the native stand-ins below saw. One test uses them, and xUnit runs a class's tests one at a time.</summary>
        private static readonly List<IntPtr> _StandInSelf = new();
        private static ulong _StandInSteamId;
        private static IntPtr _StandInName;

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvThiscall) })]
        private static IntPtr PersonaNameStandIn(IntPtr self)
        {
            _StandInSelf.Add(self);
            return _StandInName;
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvThiscall) })]
        private static int MediumAvatarStandIn(IntPtr self, ulong steamId)
        {
            _StandInSelf.Add(self);
            _StandInSteamId = steamId;
            return 42;
        }

        /// <summary>
        /// A native entry point for a stand-in. Not GetFunctionPointerForDelegate: the runtime hands such a
        /// pointer back as the original delegate, so the wrapper's own thiscall stub would never run.
        /// </summary>
        private static IntPtr NativeEntryPoint(string name)
        {
            return typeof(SteamInteropTests)
                .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
                .MethodHandle
                .GetFunctionPointer();
        }

        /// <summary>
        /// Native stand-ins sit in slots 0 and 35 of a fake SteamFriends017 and every other slot is null,
        /// so a call through the wrong slot fails rather than reaching a stand-in. The calls go through the
        /// wrapper's own thiscall stubs: both must arrive with the object pointer, the SteamID must arrive
        /// whole, and the borrowed UTF-8 name must come back as the same text.
        /// </summary>
        [Fact]
        public void TheFriendsWrapperCallsTheRightSlotsWithTheObjectAndTheWholeSteamId()
        {
            const ulong account = 76561197960287930UL;
            const string persona = "Al\u00EFce";
            _StandInSelf.Clear();
            _StandInSteamId = 0;
            _StandInName = Marshal.StringToCoTaskMemUTF8(persona);
            try
            {
                using var friends = new FakeNativeObject(80);
                friends.SetSlot(0, NativeEntryPoint(nameof(PersonaNameStandIn)));
                friends.SetSlot(35, NativeEntryPoint(nameof(MediumAvatarStandIn)));
                var wrapper = SteamClient018.Wrap<SteamFriends017>(friends.Address);

                Assert.Equal(persona, wrapper.GetPersonaName());
                Assert.Equal(42, wrapper.GetMediumFriendAvatar(account));
                Assert.Equal(account, _StandInSteamId);
                Assert.Equal(new[] { friends.Address, friends.Address }, _StandInSelf);
            }
            finally
            {
                Marshal.FreeCoTaskMem(_StandInName);
                _StandInName = IntPtr.Zero;
            }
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

            /// <summary>Points one vtable slot at a function; set before a wrapper is bound to the object.</summary>
            public void SetSlot(int index, IntPtr function)
            {
                Marshal.WriteIntPtr(this._VirtualTable, index * IntPtr.Size, function);
            }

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
            Assert.Null(SteamClient018.Wrap<SteamFriends017>(IntPtr.Zero));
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
