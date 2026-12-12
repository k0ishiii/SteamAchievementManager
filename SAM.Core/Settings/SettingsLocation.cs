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
using SAM.Core.Caching;

namespace SAM.Core.Settings
{
    /// <summary>
    /// Where SAM keeps the choices a user makes: <c>%AppData%\SAM\Settings</c>, or a <c>Settings</c>
    /// folder beside the executable when the profile cannot be written. Beside the cache rather than
    /// in it, so that clearing the cache never throws a choice away.
    /// </summary>
    public static class SettingsLocation
    {
        private const string _SettingsFolderName = "Settings";

        private static readonly object _Lock = new();
        private static string _RedirectedRoot;

        /// <summary>
        /// The folders to look in, best first: only the redirect when the tests set one, otherwise the
        /// user's profile, then the folder beside the executable. Nothing is created by asking.
        /// </summary>
        public static IReadOnlyList<string> Candidates
        {
            get
            {
                lock (_Lock)
                {
                    return _RedirectedRoot != null
                        ? new[] { _RedirectedRoot }
                        : new List<string>(CacheLocation.EnumerateCandidates(_SettingsFolderName));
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
        /// Puts every setting in <paramref name="root"/> and nowhere else. The test assembly calls this
        /// before any test runs, so that no test reads or changes the user's own settings.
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
            }
        }
    }
}
