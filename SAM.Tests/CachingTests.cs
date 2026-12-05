using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Caching;
using SAM.Core.IO;
using SAM.Core.Threading;
using Xunit;

namespace SAM.Tests
{
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class CacheKeyTests
    {
        [Fact]
        public void FromIdentityIsDeterministicAndDistinctPerIdentity()
        {
            var a = CacheKey.FromIdentity("logo:480:https://example/x.jpg");
            var b = CacheKey.FromIdentity("logo:480:https://example/x.jpg");
            var c = CacheKey.FromIdentity("logo:481:https://example/x.jpg");

            Assert.Equal(a, b);
            Assert.NotEqual(a, c);
        }

        [Fact]
        public void FromIdentityIsThirtyTwoLowercaseHexCharacters()
        {
            var key = CacheKey.FromIdentity("logo:480:https://example/x.jpg");

            Assert.Equal(32, key.Length);
            Assert.All(key, ch => Assert.Contains(ch, "0123456789abcdef"));
        }

        [Fact]
        public void ForGameLogoAndForAchievementIconShapeTheIdentity()
        {
            Assert.Equal("logo:480:u.jpg", CacheKey.ForGameLogo(480, "u.jpg"));
            Assert.Equal("achievement:480:i.jpg", CacheKey.ForAchievementIcon(480, "i.jpg"));
        }
    }

    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class DiskAssetCacheTests : IDisposable
    {
        private readonly string _Category = "selftest-" + Guid.NewGuid().ToString("N");

        [Fact]
        public async Task WriteThenReadRoundTripsTheExactBytes()
        {
            DiskAssetCache cache = new(this._Category);
            Assert.True(cache.IsEnabled);

            var key = CacheKey.FromIdentity("blob-1");
            var payload = new byte[4096];
            new Random(1234).NextBytes(payload);

            Assert.Null(await cache.TryReadAsync(key, CancellationToken.None));
            Assert.False(cache.TryGetAge(key, out _));

            Assert.True(await cache.WriteAsync(key, payload, CancellationToken.None));

            var read = await cache.TryReadAsync(key, CancellationToken.None);
            Assert.NotNull(read);
            Assert.Equal(payload, read);
            Assert.True(cache.TryGetAge(key, out var age));
            Assert.True(age < TimeSpan.FromMinutes(1));
        }

        /// <summary>
        /// An entry whose content changes under a fixed key -- the game list is one -- has to be
        /// replaced when written again. The rename that publishes a write did not overwrite, and
        /// its failure on an existing entry was taken for another process winning a race, so the
        /// first copy ever cached stayed for good: its age never moved, the list was downloaded
        /// again on every start, and offline the oldest list was all there was.
        /// </summary>
        [Fact]
        public async Task WritingAnExistingEntryReplacesIt()
        {
            DiskAssetCache cache = new(this._Category);
            var key = CacheKey.FromIdentity("rewritten");
            Assert.True(await cache.WriteAsync(key, new byte[] { 1, 2, 3 }, CancellationToken.None));
            File.SetLastWriteTimeUtc(cache.GetEntryPath(key), DateTime.UtcNow.AddDays(-1));

            Assert.True(await cache.WriteAsync(key, new byte[] { 4, 5, 6 }, CancellationToken.None));

            Assert.Equal(new byte[] { 4, 5, 6 }, await cache.TryReadAsync(key, CancellationToken.None));
            Assert.True(cache.TryGetAge(key, out var age));
            Assert.True(age < TimeSpan.FromHours(1), $"The entry still reads as {age} old.");
        }

        [Fact]
        public async Task EntriesAreShardedByTheFirstTwoHashCharacters()
        {
            DiskAssetCache cache = new(this._Category);
            var key = CacheKey.FromIdentity("blob-2");
            await cache.WriteAsync(key, new byte[] { 1, 2, 3 }, CancellationToken.None);

            var path = cache.GetEntryPath(key);
            var shard = Path.GetFileName(Path.GetDirectoryName(path));

            Assert.Equal(key.Substring(0, 2), shard);
            Assert.Equal(key + ".bin", Path.GetFileName(path));
        }

        [Fact]
        public async Task RemoveDeletesTheEntry()
        {
            DiskAssetCache cache = new(this._Category);
            var key = CacheKey.FromIdentity("blob-3");
            await cache.WriteAsync(key, new byte[] { 1, 2, 3 }, CancellationToken.None);

            Assert.True(cache.TryRemove(key));
            Assert.Null(await cache.TryReadAsync(key, CancellationToken.None));
        }

        [Fact]
        public async Task PruneRemovesStaleEntriesAndOrphanedTemporaryFiles()
        {
            DiskAssetCache cache = new(this._Category);
            var freshKey = CacheKey.FromIdentity("prune-fresh");
            var staleKey = CacheKey.FromIdentity("prune-stale");
            await cache.WriteAsync(freshKey, new byte[] { 1, 2, 3 }, CancellationToken.None);
            await cache.WriteAsync(staleKey, new byte[] { 4, 5, 6 }, CancellationToken.None);
            File.SetLastWriteTimeUtc(cache.GetEntryPath(staleKey), DateTime.UtcNow.AddDays(-200));

            // Abandoned by a write that never finished, long ago.
            var orphan = cache.GetEntryPath(freshKey) + ".abandoned.tmp";
            File.WriteAllBytes(orphan, new byte[] { 0 });
            File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddHours(-2));

            var removed = await cache.PruneAsync(TimeSpan.FromDays(90), CancellationToken.None);

            Assert.Equal(2, removed);
            Assert.Null(await cache.TryReadAsync(staleKey, CancellationToken.None));
            Assert.NotNull(await cache.TryReadAsync(freshKey, CancellationToken.None));
            Assert.False(File.Exists(orphan));
        }

        /// <summary>
        /// The prune runs in the background at startup, while artwork is being downloaded and
        /// written -- by this shell and by the other one, which shares the cache. A temporary file
        /// written a moment ago belongs to a write that is still under way.
        /// </summary>
        [Fact]
        public async Task PruneLeavesTheTemporaryFileOfAWriteStillUnderWay()
        {
            DiskAssetCache cache = new(this._Category);
            var key = CacheKey.FromIdentity("prune-in-flight");
            await cache.WriteAsync(key, new byte[] { 1 }, CancellationToken.None);

            var inFlight = cache.GetEntryPath(key) + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(inFlight, new byte[] { 0 });

            var removed = await cache.PruneAsync(TimeSpan.FromDays(90), CancellationToken.None);

            Assert.Equal(0, removed);
            Assert.True(File.Exists(inFlight));
        }

        public void Dispose()
        {
            var path = CacheLocation.GetCategoryPath(this._Category);
            if (path != null && Directory.Exists(path))
            {
                try { Directory.Delete(path, true); } catch { }
            }
        }
    }

    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class AssetCacheTests : IDisposable
    {
        private readonly string _Category = "selftest-assetcache-" + Guid.NewGuid().ToString("N");

        private static readonly MethodInfo _MarkTransientlyUnavailable = typeof(AssetCache)
            .GetMethod("MarkTransientlyUnavailable", BindingFlags.NonPublic | BindingFlags.Instance);

        private static readonly FieldInfo _TransientlyUnavailableField = typeof(AssetCache)
            .GetField("_TransientlyUnavailable", BindingFlags.NonPublic | BindingFlags.Instance);

        private static readonly FieldInfo _UnavailableField = typeof(AssetCache)
            .GetField("_Unavailable", BindingFlags.NonPublic | BindingFlags.Instance);

        [Fact]
        public async Task ATransientFailureBlocksImmediatelyThenExpiresOnceItsRetryTimeHasPassed()
        {
            AssetCache cache = new(this._Category, 1);
            try
            {
                _MarkTransientlyUnavailable.Invoke(cache, new object[] { "id" });
                var blocks = (Dictionary<string, DateTime>)_TransientlyUnavailableField.GetValue(cache);
                Assert.True(blocks.ContainsKey("id"));

                // Blocked immediately: a fresh transient block must stop GetAsync before it
                // ever reaches LoadAsync, which -- given uri == null here -- would otherwise
                // mark the identity permanently unavailable instead and mask what this is
                // actually testing.
                Assert.Null(await cache.GetAsync("id", null));
                Assert.True(blocks.ContainsKey("id"));

                // Force the retry time into the past rather than waiting out the real delay.
                blocks["id"] = DateTime.UtcNow - TimeSpan.FromSeconds(1);

                // Expired now: GetAsync must actually try again rather than trusting the
                // stale block, which this observes by the lazy expiry clearing the entry.
                await cache.GetAsync("id", null);
                Assert.False(blocks.ContainsKey("id"));
            }
            finally
            {
                cache.Dispose();
            }
        }

        [Fact]
        public void ClearTransientFailuresRemovesEveryBlockImmediately()
        {
            AssetCache cache = new(this._Category, 1);
            try
            {
                _MarkTransientlyUnavailable.Invoke(cache, new object[] { "a" });
                _MarkTransientlyUnavailable.Invoke(cache, new object[] { "b" });

                var blocks = (Dictionary<string, DateTime>)_TransientlyUnavailableField.GetValue(cache);
                Assert.Equal(2, blocks.Count);

                cache.ClearTransientFailures();

                Assert.Empty(blocks);
            }
            finally
            {
                cache.Dispose();
            }
        }

        [Fact]
        public async Task ClearTransientFailuresDoesNotResurrectAPermanentFailure()
        {
            AssetCache cache = new(this._Category, 1);
            try
            {
                // uri == null drives straight to a permanent mark, matching a 404: retrying
                // is not expected to help.
                Assert.Null(await cache.GetAsync("gone-for-good", null));

                cache.ClearTransientFailures();

                var permanent = (HashSet<string>)_UnavailableField.GetValue(cache);
                Assert.Contains("gone-for-good", permanent);
            }
            finally
            {
                cache.Dispose();
            }
        }

        public void Dispose()
        {
            var path = CacheLocation.GetCategoryPath(this._Category);
            if (path != null && Directory.Exists(path))
            {
                try { Directory.Delete(path, true); } catch { }
            }
        }
    }

    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class CacheLocationWritabilityTests
    {
        private static readonly MethodInfo _IsWritable = typeof(CacheLocation)
            .GetMethod("IsWritable", BindingFlags.NonPublic | BindingFlags.Static);

        [Fact]
        public void IsWritableReturnsTrueForAGenuinelyWritableDirectory()
        {
            var directory = Path.Combine(Path.GetTempPath(), "SAM.Tests-writable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                Assert.True((bool)_IsWritable.Invoke(null, new object[] { directory }));
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        [Fact]
        public void IsWritableReturnsFalseWithoutThrowingWhenTheProbeCannotBeCreated()
        {
            // Directory.CreateDirectory/Directory.Exists would both say a path like this
            // resolves fine, which is exactly the shape of a locked-down folder this guards
            // against -- a plain file standing in for "directory" reproduces the same shape
            // portably (writing a probe file inside it fails) without needing real ACLs.
            var file = Path.Combine(Path.GetTempPath(), "SAM.Tests-notadir-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, "x");
            try
            {
                Assert.False((bool)_IsWritable.Invoke(null, new object[] { file }));
            }
            finally
            {
                try { File.Delete(file); } catch { }
            }
        }
    }

    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class AsyncFileTests : IDisposable
    {
        private readonly string _Directory = Path.Combine(Path.GetTempPath(), "SAM.Tests-" + Guid.NewGuid().ToString("N"));

        public AsyncFileTests()
        {
            Directory.CreateDirectory(this._Directory);
        }

        [Fact]
        public async Task ConcurrentWritersToTheSameEntryLeaveExactlyOneIntactPublishAndNoTemporaryFiles()
        {
            var path = Path.Combine(this._Directory, "concurrent.bin");
            var payload = new byte[1024];
            new Random(7).NextBytes(payload);

            var writers = Enumerable.Range(0, 10)
                .Select(_ => AsyncFile.TryWriteAllBytesAtomicAsync(path, payload, CancellationToken.None))
                .ToArray();
            var results = await Task.WhenAll(writers);

            Assert.All(results, Assert.True);

            var final = await AsyncFile.TryReadAllBytesAsync(path, 1 << 20, CancellationToken.None);
            Assert.Equal(payload, final);

            Assert.Empty(Directory.GetFiles(this._Directory, "*.tmp"));
        }

        /// <summary>
        /// A replace that is blocked -- here by a reader that does not share deletion -- leaves the
        /// old bytes in place, and that is reported as the failed write it is, not as success.
        /// </summary>
        [Fact]
        public async Task AReplaceThatIsBlockedIsReportedAsAFailedWrite()
        {
            var path = Path.Combine(this._Directory, "blocked.bin");
            Assert.True(await AsyncFile.TryWriteAllBytesAtomicAsync(path, new byte[] { 1, 2, 3 }, CancellationToken.None));

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.False(await AsyncFile.TryWriteAllBytesAtomicAsync(path, new byte[] { 4, 5, 6 }, CancellationToken.None));
            }

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Empty(Directory.GetFiles(this._Directory, "*.tmp"));
        }

        [Fact]
        public async Task ReadRejectsAnOversizeOrMissingFile()
        {
            var path = Path.Combine(this._Directory, "sized.bin");
            await AsyncFile.TryWriteAllBytesAtomicAsync(path, new byte[64], CancellationToken.None);

            Assert.Null(await AsyncFile.TryReadAllBytesAsync(path, 16, CancellationToken.None));
            Assert.Null(await AsyncFile.TryReadAllBytesAsync(path + ".nope", 1 << 20, CancellationToken.None));
        }

        public void Dispose()
        {
            try { Directory.Delete(this._Directory, true); } catch { }
        }
    }

    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class TaskExtensionsTests
    {
        [Fact]
        public void ForgetDoesNotRethrowAtTheCallSite()
        {
            var faulted = Task.Run(() => throw new InvalidOperationException("boom"));

            var exception = Record.Exception(() => faulted.Forget());

            Assert.Null(exception);
        }

        [Fact]
        public async Task ForgetObservesTheFaultRatherThanLeavingItUnobserved()
        {
            // Matched by message rather than just counting notifications: this handler is
            // process-wide, and other tests running concurrently in a different collection can
            // have their own unrelated faults pass through it too.
            const string marker = "SAM.Tests.Forget.boom2";
            var sawOurs = false;
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
            {
                if (e.Exception.InnerExceptions.Any(x => x.Message == marker))
                {
                    sawOurs = true;
                }
            };
            TaskScheduler.UnobservedTaskException += handler;
            try
            {
                Task.Run(() => throw new InvalidOperationException(marker)).Forget();
                await Task.Delay(50);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                await Task.Delay(50);

                Assert.False(sawOurs);
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= handler;
            }
        }

        [Fact]
        public void ForgetRejectsNull()
        {
            Task task = null;
            Assert.Throws<ArgumentNullException>(() => task.Forget());
        }
    }
}
