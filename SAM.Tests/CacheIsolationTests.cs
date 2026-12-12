using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Caching;
using SAM.Core.Settings;
using SAM.Core.Steam;
using SAM.UI.Imaging;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The suite used to work in the user's real <c>%AppData%\SAM\Cache</c>: the caching tests
    /// wrote and deleted folders there, resolving the cache probed it with a file, and every test
    /// that opened a picker or manager window scheduled a prune of the real logo and icon caches.
    /// These pin the redirect that keeps each run in a folder of its own (<see cref="TestCacheRoot"/>)
    /// and the way the application itself still chooses its cache folder.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Integration)]
    public class CacheIsolationTests
    {
        private static readonly string _UsersSamFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SAM");

        [Fact]
        public void TheTestRunPutsEveryCacheInAFolderOfItsOwn()
        {
            // Checked before anything resolves the cache: without the redirect, resolving it would
            // probe the user's real cache folder.
            Assert.Equal(TestCacheRoot.RunFolder, CacheLocation.RedirectedRoot);
            Assert.Equal(new[] { TestCacheRoot.RunFolder }, CacheLocation.GetCandidates(CacheLocation.RedirectedRoot));

            Assert.Equal(TestCacheRoot.RunFolder, CacheLocation.Root);
            Assert.StartsWith(Path.GetTempPath(), CacheLocation.Root, StringComparison.OrdinalIgnoreCase);
            Assert.False(IsInside(CacheLocation.Root, _UsersSamFolder));

            // The categories the shells and the game list use, through each kind of cache.
            Assert.Equal(Path.Combine(TestCacheRoot.RunFolder, "lists"), new DiskAssetCache("lists").RootPath);
            using (AssetCache assets = new("achievements", 1))
            {
                Assert.Equal(Path.Combine(TestCacheRoot.RunFolder, "achievements"), assets.DiskCachePath);
            }
            using (ImageSourceCache images = new("logos", 1, 1))
            {
                Assert.Equal(Path.Combine(TestCacheRoot.RunFolder, "logos"), images.DiskCachePath);
            }
        }

        /// <summary>
        /// The hidden games are a setting, not a cache, and live in a folder of their own; a test that
        /// hid a game must never change which games the user sees in their own picker.
        /// </summary>
        [Fact]
        public void TheTestRunKeepsSettingsInAFolderOfItsOwn()
        {
            Assert.Equal(TestCacheRoot.SettingsFolder, SettingsLocation.RedirectedRoot);
            Assert.Equal(new[] { TestCacheRoot.SettingsFolder }, SettingsLocation.Candidates);
            Assert.StartsWith(Path.GetTempPath(), TestCacheRoot.SettingsFolder, StringComparison.OrdinalIgnoreCase);
            Assert.False(IsInside(TestCacheRoot.SettingsFolder, _UsersSamFolder));
        }

        [Fact]
        public void WithoutARedirectSettingsGoInTheProfileFolderFirstAndTheFolderBesideTheApplicationSecond()
        {
            Assert.Equal(
                new[]
                {
                    Path.Combine(_UsersSamFolder, "Settings"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Settings"),
                },
                CacheLocation.EnumerateCandidates("Settings"));
        }

        [Fact]
        public async Task UsingEveryKindOfCacheLeavesTheUsersRealCacheExactlyAsItWas()
        {
            var before = SnapshotOfTheUsersSamFolder();

            using (TemporaryCacheCategory category = new())
            {
                DiskAssetCache disk = new(category.Name);
                var key = CacheKey.FromIdentity("isolation");
                Assert.True(await disk.WriteAsync(key, new byte[] { 1, 2, 3 }, CancellationToken.None));
                Assert.NotNull(await disk.TryReadAsync(key, CancellationToken.None));
                await disk.PruneAsync(TimeSpan.FromTicks(1), CancellationToken.None);
                disk.TryRemove(key);

                using AssetCache assets = new(category.Name, 1);
                Assert.Null(await assets.GetAsync("isolation-missing", null));
                assets.Invalidate("isolation-missing");
            }

            // The picker's list of owned games and its hidden games, kept the way the picker keeps them.
            const ulong account = 76561197960287931UL;
            OwnedGameCache owned = new();
            await owned.SaveAsync(account, new[] { new GameListEntry(480, "normal") }, CancellationToken.None);
            Assert.Single(await owned.LoadAsync(account, CancellationToken.None));
            Assert.True(new DiskAssetCache("lists").TryRemove(OwnedGameCache.KeyFor(account)));

            var hidden = HiddenGameList.Load();
            Assert.True(hidden.Hide(480));
            Assert.True(await hidden.SaveAsync(CancellationToken.None));
            Assert.Contains(480u, HiddenGameList.Load().AppIds);
            File.Delete(Path.Combine(TestCacheRoot.SettingsFolder, HiddenGameList.FileName));

            // A SAM started meanwhile changes the folder too, so a failure says what changed: which of
            // SAM's own folders, file or folder, size and time, and never a name of the user's.
            var after = SnapshotOfTheUsersSamFolder();
            Assert.True(
                before.SequenceEqual(after),
                "The user's real SAM folder changed while the caches of this test were in use (close SAM " +
                "while the tests run): " + DescribeChanges(before, after));
        }

        [Fact]
        public void ResolveCreatesAMissingFolderAndLeavesNothingInIt()
        {
            using TemporaryFolder folder = new();
            var candidate = Path.Combine(folder.Path, "Cache");

            Assert.Equal(candidate, CacheLocation.Resolve(new[] { candidate }));

            Assert.True(Directory.Exists(candidate));
            Assert.Empty(Directory.EnumerateFileSystemEntries(candidate));
        }

        /// <summary>
        /// The writability check decides: a folder that exists but takes no new file is passed
        /// over for the next candidate, and the probe leaves nothing in either.
        /// </summary>
        [Fact]
        public void ResolvePassesOverAFolderItCannotWriteToForTheNextCandidate()
        {
            using TemporaryFolder folder = new();
            var locked = Directory.CreateDirectory(Path.Combine(folder.Path, "locked")).FullName;
            var usable = Path.Combine(folder.Path, "usable");

            DenyNewFiles(locked, true);
            try
            {
                Assert.Equal(usable, CacheLocation.Resolve(new[] { locked, usable }));
            }
            finally
            {
                DenyNewFiles(locked, false);
            }

            Assert.Empty(Directory.EnumerateFileSystemEntries(locked));
            Assert.Empty(Directory.EnumerateFileSystemEntries(usable));
        }

        /// <summary>
        /// With nothing usable the disk cache is off, rather than moved somewhere nobody chose: a
        /// redirect that cannot be used never falls back to the user's profile.
        /// </summary>
        [Fact]
        public void ResolveTurnsTheDiskCacheOffWhenNoCandidateCanBeUsed()
        {
            using TemporaryFolder folder = new();
            var file = Path.Combine(folder.Path, "a-file");
            File.WriteAllBytes(file, new byte[] { 0 });
            var locked = Directory.CreateDirectory(Path.Combine(folder.Path, "locked")).FullName;

            DenyNewFiles(locked, true);
            try
            {
                Assert.Null(CacheLocation.Resolve(new[] { file, locked }));
            }
            finally
            {
                DenyNewFiles(locked, false);
            }

            Assert.Equal(new[] { file, locked }.OrderBy(x => x, StringComparer.Ordinal), Directory.EnumerateFileSystemEntries(folder.Path).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Empty(Directory.EnumerateFileSystemEntries(locked));
        }

        [Fact]
        public void WithoutARedirectTheApplicationUsesItsProfileFolderFirstAndTheFolderBesideItSecond()
        {
            Assert.Equal(
                new[]
                {
                    Path.Combine(_UsersSamFolder, "Cache"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Cache"),
                },
                CacheLocation.GetCandidates(null));
        }

        [Fact]
        public async Task CachesOfDifferentTestsKeepTheirEntriesApartUnderConcurrentUse()
        {
            using TemporaryCacheCategory first = new();
            using TemporaryCacheCategory second = new();
            DiskAssetCache firstCache = new(first.Name);
            DiskAssetCache secondCache = new(second.Name);
            var keys = Enumerable.Range(0, 16).Select(i => CacheKey.FromIdentity("shared-" + i)).ToArray();

            // The same keys, written by both at once with different contents.
            await Task.WhenAll(keys.SelectMany(key => new[]
            {
                Task.Run(() => firstCache.WriteAsync(key, new byte[] { 1 }, CancellationToken.None)),
                Task.Run(() => secondCache.WriteAsync(key, new byte[] { 2 }, CancellationToken.None)),
            }));

            foreach (var key in keys)
            {
                Assert.Equal(new byte[] { 1 }, await firstCache.TryReadAsync(key, CancellationToken.None));
                Assert.Equal(new byte[] { 2 }, await secondCache.TryReadAsync(key, CancellationToken.None));
            }

            // Pruning one takes everything of its own and nothing of the other's.
            Assert.Equal(keys.Length, await firstCache.PruneAsync(TimeSpan.FromTicks(1), CancellationToken.None));
            foreach (var key in keys)
            {
                Assert.Null(await firstCache.TryReadAsync(key, CancellationToken.None));
                Assert.Equal(new byte[] { 2 }, await secondCache.TryReadAsync(key, CancellationToken.None));
            }
        }

        [Fact]
        public async Task ATemporaryCategoryTakesEverythingItHeldWithIt()
        {
            string path;
            using (TemporaryCacheCategory category = new())
            {
                DiskAssetCache cache = new(category.Name);
                Assert.True(await cache.WriteAsync(CacheKey.FromIdentity("a"), new byte[] { 1 }, CancellationToken.None));
                Assert.True(await cache.WriteAsync(CacheKey.FromIdentity("b"), new byte[] { 2 }, CancellationToken.None));
                path = cache.RootPath;
                Assert.True(Directory.Exists(path));
            }

            Assert.False(Directory.Exists(path));
        }

        [Fact]
        public void OnlyRunFoldersOlderThanADayAreSweptAway()
        {
            using TemporaryFolder parent = new();
            var now = DateTime.UtcNow;
            var stale = MakeFolder(parent.Path, "Cache-1-stale", now.AddDays(-2));
            var recent = MakeFolder(parent.Path, "Cache-2-recent", now.AddHours(-1));
            var unrelated = MakeFolder(parent.Path, "Other-stale", now.AddDays(-2));

            Assert.Equal(1, TestCacheRoot.RemoveStaleRuns(parent.Path, now));

            Assert.False(Directory.Exists(stale));
            Assert.True(Directory.Exists(recent));
            Assert.True(Directory.Exists(unrelated));
            Assert.Equal(0, TestCacheRoot.RemoveStaleRuns(Path.Combine(parent.Path, "missing"), now));
        }

        [Fact]
        public async Task ACancelledWriteLeavesNoTemporaryFileBehind()
        {
            using TemporaryCacheCategory category = new();
            DiskAssetCache cache = new(category.Name);
            using CancellationTokenSource cancelled = new();
            cancelled.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => cache.WriteAsync(CacheKey.FromIdentity("cancelled"), new byte[4096], cancelled.Token));

            Assert.Empty(Directory.EnumerateFiles(cache.RootPath, "*", SearchOption.AllDirectories));
        }

        [Fact]
        public async Task AWriteThatFailsLeavesNoTemporaryFileBehind()
        {
            using TemporaryCacheCategory category = new();
            DiskAssetCache cache = new(category.Name);
            var key = CacheKey.FromIdentity("blocked");

            // A folder where the entry has to go: the rename that publishes the write fails.
            Directory.CreateDirectory(cache.GetEntryPath(key));

            Assert.False(await cache.WriteAsync(key, new byte[] { 1, 2, 3 }, CancellationToken.None));

            Assert.Empty(Directory.EnumerateFiles(cache.RootPath, "*", SearchOption.AllDirectories));
        }

        private static bool IsInside(string path, string folder)
        {
            var relative = Path.GetRelativePath(folder, path);
            return relative == "." || (relative.StartsWith("..", StringComparison.Ordinal) == false && Path.IsPathRooted(relative) == false);
        }

        private static string MakeFolder(string parent, string name, DateTime lastWriteUtc)
        {
            var folder = Path.Combine(parent, name);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "entry.bin"), new byte[] { 0 });
            Directory.SetLastWriteTimeUtc(folder, lastWriteUtc);
            return folder;
        }

        /// <summary>
        /// Adds, or takes back, a rule that denies this account new files in
        /// <paramref name="folder"/>: an existing folder that takes no write, the shape of a
        /// locked-down profile.
        /// </summary>
        private static void DenyNewFiles(string folder, bool deny)
        {
            DirectoryInfo info = new(folder);
            var security = info.GetAccessControl();
            FileSystemAccessRule rule = new(
                WindowsIdentity.GetCurrent().User,
                FileSystemRights.CreateFiles,
                AccessControlType.Deny);
            if (deny == true)
            {
                security.AddAccessRule(rule);
            }
            else
            {
                security.RemoveAccessRule(rule);
            }
            info.SetAccessControl(security);
        }

        /// <summary>
        /// Every entry of the user's SAM folder with its size and last write, sorted; the folder's own
        /// last write changes whenever anything is created or deleted in it.
        /// </summary>
        private static List<string> SnapshotOfTheUsersSamFolder()
        {
            if (Directory.Exists(_UsersSamFolder) == false)
            {
                return new List<string> { "absent" };
            }

            List<string> lines = new() { "." + "|" + Directory.GetLastWriteTimeUtc(_UsersSamFolder).Ticks };
            foreach (var entry in new DirectoryInfo(_UsersSamFolder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                // A folder's listing keeps copies of each entry's size and time, and NTFS brings a copy up to date
                // only once something opens that entry. After SAM writes its cache the copy for the cache folder
                // can lag behind, and this walk opens that folder: the walk before the test would read the old
                // copy and the walk after it the true time, a change nobody made. So each entry is asked itself.
                entry.Refresh();
                if (entry.Exists == false)
                {
                    continue;
                }

                var length = entry is FileInfo file ? file.Length : -1;
                lines.Add(Path.GetRelativePath(_UsersSamFolder, entry.FullName) + "|" + length + "|" + entry.LastWriteTimeUtc.Ticks);
            }
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        /// <summary>
        /// The entries that differ, each reduced to the folder of SAM's it is in (Cache or Settings),
        /// whether it is a file or a folder, its size and its time. Names below that are left out:
        /// they are the user's games and cache keys.
        /// </summary>
        private static string DescribeChanges(List<string> before, List<string> after)
        {
            static string Shape(string line)
            {
                if (line == "absent")
                {
                    return "no SAM folder";
                }

                var fields = line.Split('|');
                var ticks = long.Parse(fields[^1], System.Globalization.CultureInfo.InvariantCulture);
                var written = new DateTime(ticks, DateTimeKind.Utc);
                if (fields[0] == ".")
                {
                    return $"the SAM folder itself, written {written:O}";
                }

                var segments = fields[0].Split(Path.DirectorySeparatorChar);
                var where = segments.Length == 1 ? "the SAM folder" : segments[0];
                var kind = fields[1] == "-1" ? "folder" : "file of " + fields[1] + " bytes";
                return $"{kind} in {where}, written {written:O}";
            }

            var gone = before.Except(after, StringComparer.Ordinal).Select(line => "before: " + Shape(line));
            var come = after.Except(before, StringComparer.Ordinal).Select(line => "after: " + Shape(line));
            return string.Join("; ", gone.Concat(come).Take(12));
        }
    }
}
