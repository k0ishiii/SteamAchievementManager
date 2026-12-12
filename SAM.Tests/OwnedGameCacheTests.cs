using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Caching;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The list of games each account owned at the last complete check, which lets the picker show
    /// them at once on the next start. The list only decides what is checked first, so a damaged
    /// or altered file must be ignored whole rather than half believed.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class OwnedGameCacheTests
    {
        [Fact]
        public void AListSurvivesBeingWrittenAndReadBack()
        {
            var games = new List<GameListEntry> { new(480, "normal"), new(220, "demo"), new(70, "mod") };

            var parsed = OwnedGameCache.TryParse(OwnedGameCache.Serialize(games));

            Assert.NotNull(parsed);
            Assert.Equal(games, parsed);
        }

        [Fact]
        public void ARepeatedGameIsKeptOnce()
        {
            var data = Encoding.UTF8.GetBytes(OwnedGameCache.Header + "\n480 normal\n480 normal\n220 demo\n");

            Assert.Equal(new[] { 480u, 220u }, OwnedGameCache.TryParse(data).Select(g => g.Id));
        }

        /// <summary>
        /// Each of these would otherwise put something on the list that Steam never named: a damaged
        /// line is not skipped, the whole file is ignored, and the full check finds every game anyway.
        /// </summary>
        [Theory]
        [InlineData("")]
        [InlineData("not the header\n480 normal\n")]
        [InlineData("SAM owned games 2\n480 normal\n")]
        [InlineData("SAM owned games 1\n480\n")]
        [InlineData("SAM owned games 1\n 480 normal\n")]
        [InlineData("SAM owned games 1\n0 normal\n")]
        [InlineData("SAM owned games 1\n-480 normal\n")]
        [InlineData("SAM owned games 1\n4294967296 normal\n")]
        [InlineData("SAM owned games 1\n480 Normal\n")]
        [InlineData("SAM owned games 1\n480 normal game\n")]
        [InlineData("SAM owned games 1\n480 normalnormalnormal\n")]
        [InlineData("SAM owned games 1\n480 ../../x\n")]
        [InlineData("SAM owned games 1\n480 normal\n\n220 demo\n")]
        [InlineData("SAM owned games 1\r\n480 normal\r\n")]
        public void AFileThatIsNotExactlyInTheFormatIsIgnoredWhole(string text)
        {
            Assert.Null(OwnedGameCache.TryParse(Encoding.UTF8.GetBytes(text)));
        }

        [Fact]
        public void BytesThatAreNotUtf8AreIgnored()
        {
            var data = Encoding.UTF8.GetBytes(OwnedGameCache.Header + "\n480 normal\n").Concat(new byte[] { 0xFF, 0xFE }).ToArray();

            Assert.Null(OwnedGameCache.TryParse(data));
        }

        [Fact]
        public void AListLongerThanAnyLibraryIsIgnored()
        {
            StringBuilder text = new(OwnedGameCache.Header + "\n");
            for (var id = 1; id <= OwnedGameCache.MaximumEntries + 1; id++)
            {
                text.Append(id.ToString(CultureInfo.InvariantCulture)).Append(" normal\n");
            }

            Assert.Null(OwnedGameCache.TryParse(Encoding.UTF8.GetBytes(text.ToString())));
        }

        /// <summary>
        /// The file name is a hash of the account, so a look at the cache folder says nothing about
        /// which accounts used SAM on this computer.
        /// </summary>
        [Fact]
        public void TheFileNameDoesNotContainTheAccountsSteamId()
        {
            var key = OwnedGameCache.KeyFor(FakeSteamAccount.DefaultSteamId);

            Assert.DoesNotContain(FakeSteamAccount.DefaultSteamId.ToString(CultureInfo.InvariantCulture), key, StringComparison.Ordinal);
            Assert.NotEqual(key, OwnedGameCache.KeyFor(FakeSteamAccount.DefaultSteamId + 1));
        }

        [Fact]
        public async Task EachAccountReadsBackOnlyItsOwnList()
        {
            OwnedGameCache cache = new();
            const ulong first = FakeSteamAccount.DefaultSteamId;
            const ulong second = FakeSteamAccount.DefaultSteamId + 7;

            await cache.SaveAsync(first, new[] { new GameListEntry(480, "normal") }, CancellationToken.None);
            await cache.SaveAsync(second, new[] { new GameListEntry(220, "demo") }, CancellationToken.None);

            Assert.Equal(new[] { 480u }, (await cache.LoadAsync(first, CancellationToken.None)).Select(g => g.Id));
            Assert.Equal(new[] { 220u }, (await cache.LoadAsync(second, CancellationToken.None)).Select(g => g.Id));
            Assert.Empty(await cache.LoadAsync(second + 1, CancellationToken.None));
        }

        [Fact]
        public async Task NoAccountMeansNoListIsReadOrWritten()
        {
            OwnedGameCache cache = new();

            await cache.SaveAsync(0, new[] { new GameListEntry(480, "normal") }, CancellationToken.None);

            Assert.Empty(await cache.LoadAsync(0, CancellationToken.None));
            Assert.False(new DiskAssetCache("lists").TryGetAge(OwnedGameCache.KeyFor(0), out _));
        }

        [Fact]
        public async Task ADamagedFileOnDiskReadsAsNoList()
        {
            OwnedGameCache cache = new();
            const ulong account = FakeSteamAccount.DefaultSteamId + 11;
            DiskAssetCache disk = new("lists");
            Assert.True(await disk.WriteAsync(OwnedGameCache.KeyFor(account), Encoding.UTF8.GetBytes("garbage"), CancellationToken.None));

            Assert.Empty(await cache.LoadAsync(account, CancellationToken.None));
        }
    }
}
