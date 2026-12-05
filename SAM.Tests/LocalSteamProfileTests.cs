using System;
using System.IO;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Exercises <see cref="LocalSteamProfile.GetPersonaName"/> and
    /// <see cref="LocalSteamProfile.GetAvatarFilePath"/> against a real, temporary
    /// <c>config/loginusers.vdf</c> (and, for the avatar, real files under
    /// <c>config/avatars</c>), since those file reads are exactly the behaviour under test.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class LocalSteamProfileTests
    {
        private sealed class TempInstall : IDisposable
        {
            public readonly string Path;

            public TempInstall()
            {
                this.Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sam-install-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(System.IO.Path.Combine(this.Path, "config"));
            }

            public void WriteLoginUsers(string content)
            {
                File.WriteAllText(System.IO.Path.Combine(this.Path, "config", "loginusers.vdf"), content);
            }

            /// <summary>Writes a tiny placeholder file under config/avatars/, creating the directory as needed.</summary>
            public string WriteAvatarFile(string fileName)
            {
                var avatarsDirectory = System.IO.Path.Combine(this.Path, "config", "avatars");
                Directory.CreateDirectory(avatarsDirectory);
                var fullPath = System.IO.Path.Combine(avatarsDirectory, fileName);
                File.WriteAllBytes(fullPath, new byte[] { 1, 2, 3 });
                return fullPath;
            }

            /// <summary>Writes a tiny placeholder file under userdata/&lt;accountId32&gt;/config/avatar.jpg.</summary>
            public string WriteUserDataAvatarFile(uint accountId32)
            {
                var configDirectory = System.IO.Path.Combine(this.Path, "userdata", accountId32.ToString(), "config");
                Directory.CreateDirectory(configDirectory);
                var fullPath = System.IO.Path.Combine(configDirectory, "avatar.jpg");
                File.WriteAllBytes(fullPath, new byte[] { 1, 2, 3 });
                return fullPath;
            }

            public void Dispose()
            {
                try
                {
                    Directory.Delete(this.Path, true);
                }
                catch (Exception)
                {
                    // Best-effort cleanup; a locked handle here should not fail the test run.
                }
            }
        }

        private const string _Sample = @"
""users""
{
	""76561197960287930""
	{
		""AccountName""		""exampleaccount""
		""PersonaName""		""Example Person""
		""avatar""		""abc123hash""
		""MostRecent""		""1""
	}
}
";

        [Fact]
        public void ReturnsThePersonaNameForAKnownSteamId()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);

            var name = LocalSteamProfile.GetPersonaName(install.Path, 76561197960287930UL);

            Assert.Equal("Example Person", name);
        }

        [Fact]
        public void ReturnsNullForASteamIdTheFileDoesNotMention()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);

            var name = LocalSteamProfile.GetPersonaName(install.Path, 1UL);

            Assert.Null(name);
        }

        [Fact]
        public void ReturnsNullWhenTheFileDoesNotExist()
        {
            using var install = new TempInstall();
            // Deliberately not writing loginusers.vdf at all.

            var name = LocalSteamProfile.GetPersonaName(install.Path, 76561197960287930UL);

            Assert.Null(name);
        }

        [Fact]
        public void ReturnsNullForAMissingInstallPath()
        {
            Assert.Null(LocalSteamProfile.GetPersonaName(null, 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetPersonaName("", 76561197960287930UL));
        }

        [Fact]
        public void ReturnsNullForASteamIdOfZero()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);

            Assert.Null(LocalSteamProfile.GetPersonaName(install.Path, 0UL));
        }

        [Fact]
        public void ReturnsNullRatherThanThrowingForACorruptFile()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers("\"users\"\n{\n\t\"orphaned-key\"\n}\n");

            var name = LocalSteamProfile.GetPersonaName(install.Path, 76561197960287930UL);

            Assert.Null(name);
        }

        // ============================ avatar ============================

        [Fact]
        public void ResolvesTheFullSuffixedJpgWhenItExists()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var expected = install.WriteAvatarFile("abc123hash_full.jpg");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void FallsBackToThePlainJpgWhenTheFullSuffixedOneIsMissing()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var expected = install.WriteAvatarFile("abc123hash.jpg");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void FallsBackToThePngWhenNeitherJpgVariantExists()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var expected = install.WriteAvatarFile("abc123hash.png");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void PrefersTheFullSuffixedJpgOverEveryOtherVariantWhenAllExist()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var preferred = install.WriteAvatarFile("abc123hash_full.jpg");
            install.WriteAvatarFile("abc123hash_medium.jpg");
            install.WriteAvatarFile("abc123hash.jpg");
            install.WriteAvatarFile("abc123hash.png");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Equal(preferred, path);
        }

        [Fact]
        public void FallsBackToTheMediumJpgWhenOnlyThatExists()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var expected = install.WriteAvatarFile("abc123hash_medium.jpg");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void PrefersTheMediumJpgOverThePlainJpgAndPngWhenBothExist()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var preferred = install.WriteAvatarFile("abc123hash_medium.jpg");
            install.WriteAvatarFile("abc123hash.jpg");
            install.WriteAvatarFile("abc123hash.png");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Equal(preferred, path);
        }

        [Fact]
        public void ReturnsNullWhenTheHashIsKnownButNoCachedFileExists()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            // Deliberately not writing any file under config/avatars/.

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Null(path);
        }

        private const string _SampleWithoutAvatar = @"
""users""
{
	""76561197960287930""
	{
		""PersonaName""		""No Avatar Here""
	}
}
";

        [Fact]
        public void ReturnsNullWhenTheAccountHasNoAvatarHashRecorded()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_SampleWithoutAvatar);
            // Deliberately not writing anything under config/avatars/ or userdata/.

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Null(path);
        }

        [Fact]
        public void AvatarLookupReturnsNullForAMissingInstallPathOrZeroSteamId()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            install.WriteAvatarFile("abc123hash_full.jpg");

            Assert.Null(LocalSteamProfile.GetAvatarFilePath(null, 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetAvatarFilePath("", 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetAvatarFilePath(install.Path, 0UL));
        }

        [Fact]
        public void AvatarLookupReturnsNullRatherThanThrowingForACorruptFile()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers("\"users\"\n{\n\t\"orphaned-key\"\n}\n");

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Null(path);
        }

        // ============================ userdata fallback ============================

        private const ulong _SteamId = 76561197960287930UL;
        private static readonly uint _AccountId32 = (uint)(_SteamId & 0xFFFFFFFFUL);

        [Fact]
        public void FallsBackToTheUserDataAvatarWhenTheHashBasedCacheHasNothing()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var expected = install.WriteUserDataAvatarFile(_AccountId32);
            // Deliberately not writing anything under config/avatars/.

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, _SteamId);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void PrefersTheHashBasedCacheOverTheUserDataFallbackWhenBothExist()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            var preferred = install.WriteAvatarFile("abc123hash_full.jpg");
            install.WriteUserDataAvatarFile(_AccountId32);

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, _SteamId);

            Assert.Equal(preferred, path);
        }

        [Fact]
        public void FallsBackToTheUserDataAvatarWhenLoginUsersVdfIsEntirelyMissing()
        {
            using var install = new TempInstall();
            // Deliberately not writing loginusers.vdf at all.
            var expected = install.WriteUserDataAvatarFile(_AccountId32);

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, _SteamId);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void FallsBackToTheUserDataAvatarWhenLoginUsersVdfIsCorrupt()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers("\"users\"\n{\n\t\"orphaned-key\"\n}\n");
            var expected = install.WriteUserDataAvatarFile(_AccountId32);

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, _SteamId);

            Assert.Equal(expected, path);
        }

        [Fact]
        public void ReturnsNullWhenNeitherTheHashBasedCacheNorTheUserDataAvatarExist()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            // Deliberately writing nothing under either config/avatars/ or userdata/.

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, _SteamId);

            Assert.Null(path);
        }

        // ============================ cdn fallback ============================

        [Fact]
        public void CdnUriIsConstructedFromTheKnownHash()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);

            var uri = LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL);

            Assert.NotNull(uri);
            Assert.Equal("https://avatars.steamstatic.com/abc123hash_full.jpg", uri.AbsoluteUri);
        }

        [Fact]
        public void CdnUriIsNullWhenNoAvatarHashIsRecorded()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_SampleWithoutAvatar);

            var uri = LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL);

            Assert.Null(uri);
        }

        [Fact]
        public void CdnUriIsNullWhenLoginUsersVdfIsEntirelyMissing()
        {
            using var install = new TempInstall();
            // Deliberately not writing loginusers.vdf at all.

            var uri = LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL);

            Assert.Null(uri);
        }

        [Fact]
        public void CdnUriIsNullForAMissingInstallPathOrZeroSteamId()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);

            Assert.Null(LocalSteamProfile.GetAvatarCdnUri(null, 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetAvatarCdnUri("", 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetAvatarCdnUri(install.Path, 0UL));
        }

        [Fact]
        public void CdnUriIsNullRatherThanThrowingForACorruptFile()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers("\"users\"\n{\n\t\"orphaned-key\"\n}\n");

            var uri = LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL);

            Assert.Null(uri);
        }

        // ============================ malformed hashes (F-12) ============================
        //
        // loginusers.vdf is not written by this application, so the avatar value in it is
        // external input that reaches Path.Combine and then a file read. These plant a real,
        // readable file outside the avatars directory and prove no spelling of the hash can
        // reach it.

        /// <summary>Builds a loginusers.vdf whose avatar value is whatever is passed in.</summary>
        private static string SampleWithAvatar(string avatar)
        {
            return "\"users\"\n{\n\t\"76561197960287930\"\n\t{\n" +
                   "\t\t\"PersonaName\"\t\t\"Example Person\"\n" +
                   "\t\t\"avatar\"\t\t\"" + avatar + "\"\n" +
                   "\t}\n}\n";
        }

        [Theory]
        [InlineData("../outside")]
        [InlineData("..\\outside")]
        [InlineData("../../outside")]
        [InlineData("..\\..\\outside")]
        [InlineData("sub/outside")]
        [InlineData("sub\\outside")]
        [InlineData("abc.123")]
        [InlineData("abc:123")]
        [InlineData("abc 123")]
        [InlineData("abc-123")]
        [InlineData("..")]
        [InlineData(".")]
        public void AMalformedAvatarHashIsRefusedRatherThanComposedIntoAPath(string hash)
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(SampleWithAvatar(hash));

            Assert.Null(LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL));
        }

        [Fact]
        public void ATraversingHashCannotReachAFileOutsideTheAvatarsDirectory()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(SampleWithAvatar("..\\outside"));

            // A real, readable file one level above the avatars directory. Composing
            // "..\outside" + "_full.jpg" against config/avatars resolves exactly onto it, so
            // without the hash check this is precisely what the lookup would hand back.
            var avatarsDirectory = System.IO.Path.Combine(install.Path, "config", "avatars");
            Directory.CreateDirectory(avatarsDirectory);
            var outside = System.IO.Path.Combine(install.Path, "config", "outside_full.jpg");
            File.WriteAllBytes(outside, new byte[] { 1, 2, 3 });

            // The escape target really is reachable by path arithmetic -- otherwise this test
            // would pass for the wrong reason.
            Assert.True(File.Exists(System.IO.Path.Combine(avatarsDirectory, "..\\outside_full.jpg")));

            var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

            Assert.Null(path);
        }

        [Fact]
        public void ARootedHashCannotReplaceTheAvatarsDirectoryEntirely()
        {
            using var install = new TempInstall();

            // Path.Combine discards its left operand when the right one is rooted, so a rooted
            // "hash" does not escape the avatars directory so much as replace it outright.
            var elsewhere = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "sam-rooted-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(elsewhere);
            var planted = System.IO.Path.Combine(elsewhere, "rooted_full.jpg");
            File.WriteAllBytes(planted, new byte[] { 1, 2, 3 });

            try
            {
                install.WriteLoginUsers(SampleWithAvatar(System.IO.Path.Combine(elsewhere, "rooted")));

                var path = LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL);

                Assert.Null(path);
                Assert.NotEqual(planted, path);
            }
            finally
            {
                try
                {
                    Directory.Delete(elsewhere, true);
                }
                catch (Exception)
                {
                    // Best-effort cleanup.
                }
            }
        }

        [Fact]
        public void AnAbsurdlyLongHashIsRefused()
        {
            using var install = new TempInstall();
            install.WriteLoginUsers(SampleWithAvatar(new string('a', 65)));

            Assert.Null(LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL));
            Assert.Null(LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL));
        }

        [Fact]
        public void AHashAtTheLengthLimitIsStillAccepted()
        {
            // The bound rejects the absurd, not the merely long: a 64-character hash is fine,
            // and a real Steam hash is shorter than that.
            using var install = new TempInstall();
            var hash = new string('a', 64);
            install.WriteLoginUsers(SampleWithAvatar(hash));
            var expected = install.WriteAvatarFile(hash + "_full.jpg");

            Assert.Equal(expected, LocalSteamProfile.GetAvatarFilePath(install.Path, 76561197960287930UL));
        }

        [Fact]
        public void ARefusedHashStillFallsBackToTheUserDataAvatar()
        {
            // Refusing the hash must not cost the account the avatar it legitimately has.
            using var install = new TempInstall();
            install.WriteLoginUsers(SampleWithAvatar("../outside"));
            var expected = install.WriteUserDataAvatarFile(_AccountId32);

            Assert.Equal(expected, LocalSteamProfile.GetAvatarFilePath(install.Path, _SteamId));
        }

        [Fact]
        public void CdnUriIsOfferedRegardlessOfWhetherALocalFileAlsoExists()
        {
            // GetAvatarCdnUri is a pure construction, independent of GetAvatarFilePath's own
            // local-first preference -- the caller (ActiveAccountBadge) is the one that only
            // reaches for this after a local decode has already failed.
            using var install = new TempInstall();
            install.WriteLoginUsers(_Sample);
            install.WriteAvatarFile("abc123hash_full.jpg");

            var uri = LocalSteamProfile.GetAvatarCdnUri(install.Path, 76561197960287930UL);

            Assert.NotNull(uri);
            Assert.Equal("https://avatars.steamstatic.com/abc123hash_full.jpg", uri.AbsoluteUri);
        }
    }
}
