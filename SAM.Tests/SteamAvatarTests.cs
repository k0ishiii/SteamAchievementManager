using System;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The avatar read sequence and the pixels it produces, against stand-ins for Steam's three calls:
    /// every special handle Steam documents, every size it must refuse, and the exact byte order WPF needs.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class SteamAvatarTests
    {
        private const ulong Account = FakeSteamAccount.DefaultSteamId;

        private static AvatarRead Read(int handle, int width = 2, int height = 2, bool sizeOk = true, bool pixelsOk = true)
        {
            return SteamAvatarReader.Read(
                Account,
                _ => handle,
                (int _, out int w, out int h) =>
                {
                    w = width;
                    h = height;
                    return sizeOk;
                },
                (_, buffer) =>
                {
                    for (var i = 0; i < buffer.Length; i++)
                    {
                        buffer[i] = (byte)i;
                    }

                    return pixelsOk;
                });
        }

        [Fact]
        public void RgbaFromSteamBecomesBgraForTheScreen()
        {
            byte[] rgba = { 1, 2, 3, 4, 5, 6, 7, 8 };

            var avatar = AccountAvatar.FromRgba(Account, 2, 1, rgba);

            Assert.Equal(new byte[] { 3, 2, 1, 4, 7, 6, 5, 8 }, avatar.CopyPixels());
            Assert.Equal(8, avatar.Stride);
            Assert.Equal(Account, avatar.SteamId);
        }

        [Fact]
        public void TheAvatarKeepsItsOwnCopyOfThePixels()
        {
            byte[] rgba = { 1, 2, 3, 4 };
            var avatar = AccountAvatar.FromRgba(Account, 1, 1, rgba);

            rgba[0] = 99;
            avatar.CopyPixels()[1] = 99;

            Assert.Equal(new byte[] { 3, 2, 1, 4 }, avatar.CopyPixels());
        }

        [Theory]
        [InlineData(0, 2, 16)]
        [InlineData(2, 0, 16)]
        [InlineData(-2, -2, 16)]
        [InlineData(AccountAvatar.MaximumSide + 1, 1, (AccountAvatar.MaximumSide + 1) * 4)]
        [InlineData(2, 2, 15)]
        [InlineData(2, 2, 17)]
        public void PixelsThatCannotBeAnAvatarAreRefused(int width, int height, int length)
        {
            Assert.Null(AccountAvatar.FromRgba(Account, width, height, new byte[length]));
        }

        [Fact]
        public void AnAvatarWithoutAnOwnerIsRefused()
        {
            Assert.Null(AccountAvatar.FromRgba(0, 1, 1, new byte[4]));
            Assert.Null(AccountAvatar.FromRgba(Account, 1, 1, null));
        }

        [Fact]
        public void AHandleSteamCanReadBecomesTheAccountsAvatar()
        {
            var read = Read(handle: 7);

            Assert.Equal(AvatarReadStatus.Ready, read.Status);
            Assert.Equal(2, read.Avatar.Width);
            Assert.Equal(2, read.Avatar.Height);
            Assert.Equal(Account, read.Avatar.SteamId);
        }

        [Fact]
        public void MinusOneMeansSteamIsStillFetchingTheImage()
        {
            var read = Read(handle: -1);

            Assert.Equal(AvatarReadStatus.Loading, read.Status);
            Assert.Null(read.Avatar);
        }

        [Fact]
        public void ZeroMeansTheAccountHasNoAvatar()
        {
            Assert.Equal(AvatarReadStatus.None, Read(handle: 0).Status);
        }

        [Fact]
        public void ANegativeHandleSteamDoesNotDocumentIsInvalid()
        {
            Assert.Equal(AvatarReadStatus.Invalid, Read(handle: -2).Status);
        }

        [Theory]
        [InlineData(0, 64)]
        [InlineData(64, -1)]
        [InlineData(AccountAvatar.MaximumSide + 1, 64)]
        [InlineData(int.MaxValue, int.MaxValue)]
        public void ASizeNoAvatarHasIsInvalidAndAllocatesNothing(int width, int height)
        {
            var asked = false;
            var read = SteamAvatarReader.Read(
                Account,
                _ => 7,
                (int _, out int w, out int h) =>
                {
                    w = width;
                    h = height;
                    return true;
                },
                (_, _) =>
                {
                    asked = true;
                    return true;
                });

            Assert.Equal(AvatarReadStatus.Invalid, read.Status);
            Assert.False(asked);
        }

        [Fact]
        public void ASizeSteamCannotReportIsInvalid()
        {
            Assert.Equal(AvatarReadStatus.Invalid, Read(handle: 7, sizeOk: false).Status);
        }

        [Fact]
        public void PixelsSteamCannotCopyAreInvalid()
        {
            Assert.Equal(AvatarReadStatus.Invalid, Read(handle: 7, pixelsOk: false).Status);
        }

        [Fact]
        public void TheBufferHandedToSteamIsExactlyTheImage()
        {
            var length = -1;
            SteamAvatarReader.Read(
                Account,
                _ => 7,
                (int _, out int w, out int h) =>
                {
                    w = 64;
                    h = 64;
                    return true;
                },
                (_, buffer) =>
                {
                    length = buffer.Length;
                    return true;
                });

            Assert.Equal(64 * 64 * 4, length);
        }

        [Fact]
        public void NoSteamIdOrNoInterfaceIsNotAnAvatar()
        {
            Func<ulong, int> handle = _ => 7;
            SteamAvatarReader.ImageSizeReader size = (int _, out int w, out int h) => { w = h = 1; return true; };
            SteamAvatarReader.ImageRgbaReader pixels = (_, _) => true;

            Assert.Equal(AvatarReadStatus.Invalid, SteamAvatarReader.Read(0, handle, size, pixels).Status);
            Assert.Equal(AvatarReadStatus.Unavailable, SteamAvatarReader.Read(Account, null, size, pixels).Status);
        }

        /// <summary>A default result must never claim an avatar it does not have.</summary>
        [Fact]
        public void ADefaultReadIsInvalidNotReady()
        {
            AvatarRead read = default;

            Assert.Equal(AvatarReadStatus.Invalid, read.Status);
            Assert.Equal(AvatarReadStatus.Invalid, AvatarRead.Of(null).Status);
            Assert.Equal(AvatarReadStatus.Invalid, AvatarRead.WithStatus(AvatarReadStatus.Ready).Status);
        }
    }
}
