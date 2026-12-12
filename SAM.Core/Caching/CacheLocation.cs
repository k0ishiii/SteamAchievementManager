/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System;
using System.Collections.Generic;
using System.IO;

namespace SAM.Core.Caching
{
    /// <summary>
    /// Resolves the root directory used for on-disk caches. Prefers
    /// <c>%AppData%\SAM\Cache</c> and falls back to a <c>Cache</c> directory next to the
    /// executable so the tool keeps working when run from read-only or portable locations.
    /// </summary>
    public static class CacheLocation
    {
        private const string _VendorFolderName = "SAM";
        private const string _CacheFolderName = "Cache";

        private static readonly object _Lock = new();
        private static bool _IsResolved;
        private static string _Root;
        private static string _RedirectedRoot;

        /// <summary>
        /// The cache root, or <see langword="null"/> when no writable location exists. A
        /// null root disables disk caching without disabling the application.
        /// </summary>
        public static string Root
        {
            get
            {
                lock (_Lock)
                {
                    if (_IsResolved == false)
                    {
                        _Root = Resolve(GetCandidates(_RedirectedRoot));
                        _IsResolved = true;
                    }
                    return _Root;
                }
            }
        }

        /// <summary>
        /// The folder set by <see cref="RedirectForTests"/>, or <see langword="null"/> in the
        /// application, which never sets one.
        /// </summary>
        internal static string RedirectedRoot
        {
            get
            {
                lock (_Lock)
                {
                    return _RedirectedRoot;
                }
            }
        }

        /// <summary>
        /// Puts every cache in <paramref name="root"/> and nowhere else, and forgets the
        /// location resolved so far. The test assembly calls this before any test runs, so that
        /// no test reads, writes or prunes the user's real cache.
        /// </summary>
        internal static void RedirectForTests(string root)
        {
            if (string.IsNullOrEmpty(root) == true)
            {
                throw new ArgumentNullException(nameof(root));
            }

            lock (_Lock)
            {
                _RedirectedRoot = root;
                _Root = null;
                _IsResolved = false;
            }
        }

        public static string GetCategoryPath(string category)
        {
            if (string.IsNullOrEmpty(category) == true)
            {
                throw new ArgumentNullException(nameof(category));
            }

            var root = Root;
            return root == null
                ? null
                : Path.Combine(root, category);
        }

        /// <summary>
        /// The folders to try, best first: only the redirect when there is one; otherwise the
        /// user's profile, then the folder beside the executable.
        /// </summary>
        internal static IEnumerable<string> GetCandidates(string redirectedRoot)
        {
            return redirectedRoot != null
                ? new[] { redirectedRoot }
                : EnumerateCandidates(_CacheFolderName);
        }

        /// <summary>
        /// The first candidate that exists or can be created, and that a file can really be
        /// written to; <see langword="null"/> when there is none.
        /// </summary>
        internal static string Resolve(IEnumerable<string> candidates)
        {
            foreach (var candidate in candidates)
            {
                if (string.IsNullOrEmpty(candidate) == true)
                {
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(candidate);
                }
                catch (Exception)
                {
                    // Try the next candidate; caching is optional.
                    continue;
                }

                if (IsWritable(candidate) == true)
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// <see cref="Directory.CreateDirectory(string)"/> succeeds on a directory that already exists
        /// even when this process cannot write to it, which is exactly the shape of a locked-
        /// down or roaming profile: the first candidate resolves as usable, every real write
        /// afterwards fails silently, and the executable-adjacent fallback never gets a
        /// chance. A genuine write-and-delete is the only way to actually tell.
        /// </summary>
        private static bool IsWritable(string directory)
        {
            var probePath = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.WriteByte(0);
                }
                File.Delete(probePath);
                return true;
            }
            catch (Exception)
            {
                try
                {
                    File.Delete(probePath);
                }
                catch (Exception)
                {
                    // Best-effort cleanup only.
                }
                return false;
            }
        }

        /// <summary>
        /// <c>%AppData%\SAM\<paramref name="folderName"/></c>, then <paramref name="folderName"/> beside the
        /// executable. Shared with <see cref="Settings.SettingsLocation"/>, which keeps the user's choices
        /// beside the cache rather than in it.
        /// </summary>
        internal static IEnumerable<string> EnumerateCandidates(string folderName)
        {
            string applicationData;
            try
            {
                applicationData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            }
            catch (Exception)
            {
                applicationData = null;
            }

            if (string.IsNullOrEmpty(applicationData) == false)
            {
                yield return Path.Combine(applicationData, _VendorFolderName, folderName);
            }

            string baseDirectory;
            try
            {
                baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            }
            catch (Exception)
            {
                baseDirectory = null;
            }

            if (string.IsNullOrEmpty(baseDirectory) == false)
            {
                yield return Path.Combine(baseDirectory, folderName);
            }
        }
    }
}
