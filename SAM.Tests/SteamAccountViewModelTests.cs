using System;
using System.Collections.Generic;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The account badge's model against a fake Steam: the states it can be in, what moves it between
    /// them, and that it never shows an avatar other than the opened account's.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class SteamAccountViewModelTests
    {
        private const ulong Opened = FakeSteamAccount.DefaultSteamId;
        private const ulong Other = FakeSteamAccount.DefaultSteamId + 1;

        private static FakeLibrary SteamWith(AccountAvatar avatar, string name = "Alice")
        {
            return new FakeLibrary { PersonaName = name, AvatarReader = _ => AvatarRead.Of(avatar) };
        }

        private static void PollChecks(SteamAccountViewModel account, int checks)
        {
            for (var i = 0; i < SteamAccountViewModel.PollInterval * checks; i++)
            {
                account.Poll();
            }
        }

        [Fact]
        public void TheOpenedAccountShowsWithItsPersonaNameAndAvatar()
        {
            var avatar = FakeSteamAccount.TestAvatar(Opened);
            SteamAccountViewModel account = new(SteamWith(avatar));

            Assert.Equal(SteamAccountState.Ready, account.State);
            Assert.Equal("Alice", account.DisplayName);
            Assert.Same(avatar, account.Avatar);
            Assert.False(account.NeedsAttention);
            Assert.Equal("Steam account Alice (SteamID64 76561197960287930).", account.Description);
        }

        [Fact]
        public void TheAvatarIsAskedForTheOpenedAccountOnly()
        {
            List<ulong> asked = new();
            FakeLibrary steam = new() { AvatarReader = id => { asked.Add(id); return AvatarRead.WithStatus(AvatarReadStatus.None); } };

            _ = new SteamAccountViewModel(steam);

            Assert.Equal(new[] { Opened }, asked);
        }

        [Fact]
        public void AnAvatarStillLoadingShowsTheGlyphUntilSteamSaysItHasArrived()
        {
            var avatar = FakeSteamAccount.TestAvatar(Opened);
            FakeLibrary steam = new() { AvatarReader = _ => AvatarRead.WithStatus(AvatarReadStatus.Loading) };
            SteamAccountViewModel account = new(steam);

            Assert.Equal(SteamAccountState.Loading, account.State);
            Assert.Null(account.Avatar);

            steam.AvatarReader = _ => AvatarRead.Of(avatar);
            steam.RaiseAvatarLoaded(Opened);

            Assert.Equal(SteamAccountState.Ready, account.State);
            Assert.Same(avatar, account.Avatar);
        }

        [Fact]
        public void AnAvatarLoadedForAnotherAccountReadsNothing()
        {
            FakeLibrary steam = new() { AvatarReader = _ => AvatarRead.WithStatus(AvatarReadStatus.Loading) };
            SteamAccountViewModel account = new(steam);
            var reads = steam.AvatarReads;

            steam.RaiseAvatarLoaded(Other);

            Assert.Equal(reads, steam.AvatarReads);
            Assert.Equal(SteamAccountState.Loading, account.State);
        }

        /// <summary>
        /// Steam posts AvatarImageLoaded once. If it came before the badge was listening, a badge that only
        /// waited for it would show the loading glyph for the rest of the session.
        /// </summary>
        [Fact]
        public void AnAvatarStillLoadingIsAskedForAgainOnTheNextCheck()
        {
            var avatar = FakeSteamAccount.TestAvatar(Opened);
            FakeLibrary steam = new() { AvatarReader = _ => AvatarRead.WithStatus(AvatarReadStatus.Loading) };
            SteamAccountViewModel account = new(steam);

            steam.AvatarReader = _ => AvatarRead.Of(avatar);
            PollChecks(account, 1);

            Assert.Same(avatar, account.Avatar);
        }

        [Fact]
        public void AnAccountWithoutAnAvatarShowsItsNameAndTheGlyph()
        {
            FakeLibrary steam = new() { PersonaName = "Alice" };
            SteamAccountViewModel account = new(steam);

            Assert.Equal(SteamAccountState.NoAvatar, account.State);
            Assert.Equal("Alice", account.DisplayName);
            Assert.Null(account.Avatar);
            Assert.False(account.NeedsAttention);
        }

        [Fact]
        public void AnImageSteamCannotHandOverIsAFailureNotAPicture()
        {
            FakeLibrary steam = new() { AvatarReader = _ => AvatarRead.WithStatus(AvatarReadStatus.Invalid) };
            SteamAccountViewModel account = new(steam);

            Assert.Equal(SteamAccountState.Failed, account.State);
            Assert.Null(account.Avatar);
            Assert.Contains("could not be read", account.Description);
        }

        [Fact]
        public void AnImageOfAnotherAccountIsNeverShown()
        {
            SteamAccountViewModel account = new(SteamWith(FakeSteamAccount.TestAvatar(Other)));

            Assert.Equal(SteamAccountState.Failed, account.State);
            Assert.Null(account.Avatar);
        }

        [Fact]
        public void AClientWithoutTheFriendsInterfaceShowsTheSteamIdAndAsksForNothing()
        {
            FakeLibrary steam = new() { CanReadProfile = false };
            SteamAccountViewModel account = new(steam);

            Assert.Equal(SteamAccountState.Unavailable, account.State);
            Assert.Equal("76561197960287930", account.DisplayName);
            Assert.Null(account.Avatar);
            Assert.Equal(0, steam.PersonaNameReads);
            Assert.Equal(0, steam.AvatarReads);
        }

        [Fact]
        public void AnUnknownPersonaNameFallsBackToTheSteamId()
        {
            SteamAccountViewModel account = new(SteamWith(FakeSteamAccount.TestAvatar(Opened), name: null));

            Assert.Null(account.PersonaName);
            Assert.Equal("76561197960287930", account.DisplayName);
        }

        [Theory]
        [InlineData("  Alice  ", "Alice")]
        [InlineData("Al\u0007ice", "Alice")]
        [InlineData("\t\r\n", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void PersonaNamesAreCleanedBeforeTheyAreShown(string raw, string expected)
        {
            Assert.Equal(expected, SteamAccountViewModel.NormalizePersonaName(raw));
        }

        [Fact]
        public void AnOverlongPersonaNameIsCutWithoutSplittingACharacter()
        {
            var raw = new string('a', SteamAccountViewModel.MaximumNameLength - 2) + "\U0001F600" + "bbb";

            var shown = SteamAccountViewModel.NormalizePersonaName(raw);

            Assert.Equal(new string('a', SteamAccountViewModel.MaximumNameLength - 2) + "\u2026", shown);
        }

        [Fact]
        public void AnOverlongPersonaNameIsCutToTheLimitEllipsisIncluded()
        {
            var shown = SteamAccountViewModel.NormalizePersonaName(new string('x', 100));

            Assert.Equal(new string('x', SteamAccountViewModel.MaximumNameLength - 1) + "\u2026", shown);
        }

        [Fact]
        public void APersonaNameExactlyAtTheLimitIsKeptWhole()
        {
            var raw = new string('x', SteamAccountViewModel.MaximumNameLength);

            Assert.Equal(raw, SteamAccountViewModel.NormalizePersonaName(raw));
        }

        [Fact]
        public void ARenameSeenBySteamUpdatesTheNameOnScreen()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            SteamAccountViewModel account = new(steam);
            List<string> raised = new();
            account.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            steam.PersonaName = "Bob";
            steam.RaisePersonaStateChanged(Opened, PersonaChangeFlags.Name);

            Assert.Equal("Bob", account.DisplayName);
            Assert.Contains(nameof(SteamAccountViewModel.DisplayName), raised);
        }

        [Fact]
        public void ANewAvatarSeenBySteamReplacesTheOldOne()
        {
            var first = FakeSteamAccount.TestAvatar(Opened, shade: 10);
            var second = FakeSteamAccount.TestAvatar(Opened, shade: 90);
            var steam = SteamWith(first);
            SteamAccountViewModel account = new(steam);

            steam.AvatarReader = _ => AvatarRead.Of(second);
            steam.RaisePersonaStateChanged(Opened, PersonaChangeFlags.Avatar);

            Assert.Same(second, account.Avatar);
        }

        [Fact]
        public void PersonaChangesOfOtherAccountsReadNothing()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            _ = new SteamAccountViewModel(steam);
            var names = steam.PersonaNameReads;
            var avatars = steam.AvatarReads;

            steam.RaisePersonaStateChanged(Other, PersonaChangeFlags.Name | PersonaChangeFlags.Avatar);

            Assert.Equal(names, steam.PersonaNameReads);
            Assert.Equal(avatars, steam.AvatarReads);
        }

        [Fact]
        public void TheSignedInAccountIsCheckedOncePerPollInterval()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            SteamAccountViewModel account = new(steam);

            for (var i = 0; i < SteamAccountViewModel.PollInterval - 1; i++)
            {
                account.Poll();
            }

            Assert.Equal(0, steam.CurrentSteamIdReads);

            account.Poll();

            Assert.Equal(1, steam.CurrentSteamIdReads);
        }

        [Fact]
        public void OneDifferentReadingIsNotEnoughToCallItAnAccountSwitch()
        {
            var avatar = FakeSteamAccount.TestAvatar(Opened);
            var steam = SteamWith(avatar);
            SteamAccountViewModel account = new(steam);
            var announced = 0;
            account.AccountChanged += () => announced++;

            steam.SignedInSteamId = Other;
            PollChecks(account, 1);
            steam.SignedInSteamId = null;
            PollChecks(account, 1);

            Assert.Equal(SteamAccountState.Ready, account.State);
            Assert.Same(avatar, account.Avatar);
            Assert.Equal(0, announced);
        }

        [Fact]
        public void AnAccountSwitchClearsTheAvatarAndIsAnnouncedOnce()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            SteamAccountViewModel account = new(steam);
            var announced = 0;
            account.AccountChanged += () => announced++;

            steam.SignedInSteamId = Other;
            PollChecks(account, 2);

            Assert.Equal(SteamAccountState.AccountChanged, account.State);
            Assert.Null(account.Avatar);
            Assert.Null(account.PersonaName);
            Assert.Equal("Account changed", account.DisplayName);
            Assert.True(account.NeedsAttention);
            Assert.Equal(1, announced);

            PollChecks(account, 5);

            Assert.Equal(1, announced);
        }

        /// <summary>
        /// Once Steam answers for another account, nothing may bring the first account's avatar back:
        /// not a switch back, and not a late callback about it.
        /// </summary>
        [Fact]
        public void AfterAnAccountSwitchNothingBringsTheOldAvatarBack()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            SteamAccountViewModel account = new(steam);
            steam.SignedInSteamId = Other;
            PollChecks(account, 2);
            var reads = steam.AvatarReads;

            steam.RaiseAvatarLoaded(Opened);
            steam.RaisePersonaStateChanged(Opened, PersonaChangeFlags.Avatar | PersonaChangeFlags.Name);
            steam.SignedInSteamId = null;
            PollChecks(account, 2);

            Assert.Equal(SteamAccountState.AccountChanged, account.State);
            Assert.Null(account.Avatar);
            Assert.Equal(reads, steam.AvatarReads);
        }

        [Fact]
        public void SigningOutClearsTheAvatarAndSigningBackInReadsItAfresh()
        {
            var avatar = FakeSteamAccount.TestAvatar(Opened);
            var steam = SteamWith(avatar);
            SteamAccountViewModel account = new(steam);

            steam.SignedInSteamId = 0;
            PollChecks(account, 2);

            Assert.Equal(SteamAccountState.SignedOut, account.State);
            Assert.Null(account.Avatar);
            Assert.Equal("Not signed in", account.DisplayName);
            var reads = steam.AvatarReads;

            steam.SignedInSteamId = null;
            PollChecks(account, 1);

            Assert.Equal(SteamAccountState.Ready, account.State);
            Assert.Same(avatar, account.Avatar);
            Assert.Equal(reads + 1, steam.AvatarReads);
        }

        [Fact]
        public void ADisconnectClearsEverythingAndIsFinal()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            SteamAccountViewModel account = new(steam);

            steam.SimulateDisconnect();
            var avatarReads = steam.AvatarReads;
            var idReads = steam.CurrentSteamIdReads;
            steam.RaisePersonaStateChanged(Opened, PersonaChangeFlags.Avatar);
            PollChecks(account, 2);

            Assert.Equal(SteamAccountState.Disconnected, account.State);
            Assert.Null(account.Avatar);
            Assert.Equal("Steam not running", account.DisplayName);
            Assert.Equal(avatarReads, steam.AvatarReads);
            Assert.Equal(idReads, steam.CurrentSteamIdReads);
        }

        [Fact]
        public void ASteamAlreadyGoneStartsDisconnectedWithoutAskingForAnything()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            steam.SimulateDisconnect();

            SteamAccountViewModel account = new(steam);

            Assert.Equal(SteamAccountState.Disconnected, account.State);
            Assert.Equal(0, steam.AvatarReads);
            Assert.Equal(0, steam.PersonaNameReads);
        }

        [Fact]
        public void FailingSteamReadsShowAFailureInsteadOfThrowing()
        {
            ThrowingAccountSource steam = new();

            SteamAccountViewModel account = new(steam);
            PollChecks(account, 3);

            Assert.Equal(SteamAccountState.Failed, account.State);
            Assert.Null(account.PersonaName);
            Assert.Null(account.Avatar);
        }

        [Fact]
        public void DisposingStopsListeningToSteam()
        {
            var avatar = FakeSteamAccount.TestAvatar(Opened);
            var steam = SteamWith(avatar);
            SteamAccountViewModel account = new(steam);

            account.Dispose();
            steam.RaisePersonaStateChanged(Opened, PersonaChangeFlags.Avatar);
            steam.SimulateDisconnect();

            Assert.Equal(1, steam.AvatarReads);
            Assert.Equal(SteamAccountState.Ready, account.State);
        }

        [Fact]
        public void AStateChangeIsAnnouncedForEveryPropertyTheBadgeBindsTo()
        {
            var steam = SteamWith(FakeSteamAccount.TestAvatar(Opened));
            SteamAccountViewModel account = new(steam);
            HashSet<string> raised = new();
            account.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            steam.SimulateDisconnect();

            Assert.Contains(nameof(SteamAccountViewModel.State), raised);
            Assert.Contains(nameof(SteamAccountViewModel.Avatar), raised);
            Assert.Contains(nameof(SteamAccountViewModel.DisplayName), raised);
            Assert.Contains(nameof(SteamAccountViewModel.NeedsAttention), raised);
            Assert.Contains(nameof(SteamAccountViewModel.Description), raised);
        }

        /// <summary>A Steam whose every read throws, as a broken pipe might.</summary>
        private sealed class ThrowingAccountSource : ISteamAccountSource
        {
            public ulong ActiveSteamId => Opened;

            public ulong CurrentSteamId => throw new InvalidOperationException("pipe");

            public bool IsConnected => true;

            public bool CanReadProfile => true;

            public event Action Disconnected
            {
                add { }
                remove { }
            }

            public event Action<ulong, int> PersonaStateChanged
            {
                add { }
                remove { }
            }

            public event Action<ulong> AvatarLoaded
            {
                add { }
                remove { }
            }

            public string GetPersonaName() => throw new InvalidOperationException("pipe");

            public AvatarRead ReadAvatar(ulong steamId) => throw new InvalidOperationException("pipe");
        }
    }
}
