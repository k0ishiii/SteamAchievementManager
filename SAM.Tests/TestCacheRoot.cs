using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using SAM.Core.Caching;
using SAM.Core.Settings;

namespace SAM.Tests
{
    /// <summary>
    /// Gives each test run a cache folder of its own and points every cache at it before any
    /// test runs. The suite used to work in the user's real <c>%AppData%\SAM\Cache</c>: the
    /// caching tests wrote and deleted folders there, resolving the cache probed it with a file,
    /// and every test that opened a picker or manager window scheduled a prune of the real logo
    /// and icon caches.
    /// </summary>
    internal static class TestCacheRoot
    {
        private const string _RunFolderPrefix = "Cache-";

        /// <summary>
        /// A run's folder is removed when its test process exits. One left by a process that was
        /// killed is removed by a later run, once it is this old: a younger one may belong to a
        /// run still going on in parallel.
        /// </summary>
        private static readonly TimeSpan _StaleRunAge = TimeSpan.FromDays(1);

        /// <summary>The folder that holds every run's folder: <c>%TEMP%\SAM.Tests</c>.</summary>
        public static string Parent { get; } = Path.Combine(Path.GetTempPath(), "SAM.Tests");

        /// <summary>This run's settings folder, inside <see cref="RunFolder"/> so it goes with it.</summary>
        public static string SettingsFolder => Path.Combine(RunFolder, "Settings");

        /// <summary>This run's cache folder, which every cache of the run lives in.</summary>
        public static string RunFolder { get; } = Path.Combine(
            Parent,
            _RunFolderPrefix
                + Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
                + "-"
                + Guid.NewGuid().ToString("N"));

        [ModuleInitializer]
        [SuppressMessage(
            "Usage",
            "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
            Justification = "The test assembly is no library: this is its start-up, and it has to run before any test does.")]
        internal static void Initialize()
        {
            RemoveStaleRuns(Parent, DateTime.UtcNow);
            CacheLocation.RedirectForTests(RunFolder);
            SettingsLocation.RedirectForTests(SettingsFolder);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(RunFolder);
        }

        /// <summary>
        /// Removes the run folders in <paramref name="parent"/> last written before
        /// <see cref="_StaleRunAge"/> ago, and nothing else. Returns how many it removed.
        /// </summary>
        internal static int RemoveStaleRuns(string parent, DateTime utcNow)
        {
            var removed = 0;
            try
            {
                if (Directory.Exists(parent) == false)
                {
                    return 0;
                }

                foreach (var folder in Directory.EnumerateDirectories(parent, _RunFolderPrefix + "*"))
                {
                    if (Directory.GetLastWriteTimeUtc(folder) < utcNow - _StaleRunAge && TryDelete(folder) == true)
                    {
                        removed++;
                    }
                }
            }
            catch (IOException)
            {
                // Housekeeping only: a folder that cannot be listed is tried again next run.
            }
            catch (UnauthorizedAccessException)
            {
            }
            return removed;
        }

        internal static bool TryDelete(string folder)
        {
            try
            {
                if (Directory.Exists(folder) == true)
                {
                    Directory.Delete(folder, true);
                }
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A cache category of one test's own, inside the run's folder. Disposing it removes its
    /// folder with everything in it, also when the test failed.
    /// </summary>
    internal sealed class TemporaryCacheCategory : IDisposable
    {
        public string Name { get; } = "test-" + Guid.NewGuid().ToString("N");

        public void Dispose()
        {
            var path = CacheLocation.GetCategoryPath(this.Name);
            if (path != null)
            {
                TestCacheRoot.TryDelete(path);
            }
        }
    }

    /// <summary>
    /// An empty folder of one test's own in <c>%TEMP%</c>, removed with everything in it when
    /// disposed.
    /// </summary>
    internal sealed class TemporaryFolder : IDisposable
    {
        public TemporaryFolder()
        {
            Directory.CreateDirectory(this.Path);
        }

        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "SAM.Tests-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            TestCacheRoot.TryDelete(this.Path);
        }
    }
}
