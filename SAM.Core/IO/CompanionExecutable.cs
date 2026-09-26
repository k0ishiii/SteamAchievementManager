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
using System.Diagnostics;
using System.IO;

namespace SAM.Core.IO
{
    /// <summary>
    /// Finds the other shell -- the picker from the manager, or the manager from the picker --
    /// as an absolute path, so starting it never involves a search.
    /// </summary>
    /// <remarks>
    /// A bare file name handed to <c>CreateProcess</c> is resolved against the calling program's
    /// own folder, then the <em>current working directory</em>, then <c>PATH</c> -- and never
    /// against <see cref="ProcessStartInfo.WorkingDirectory"/>, which only says where the new
    /// process starts. When the other shell is not in the first of those places, whatever file
    /// of that name sits in the second or third is what runs. 8.1.0 closed that for the picker
    /// starting the manager; the manager starting the picker named its target the old way, and
    /// this is the one place both directions now resolve through.
    /// </remarks>
    public static class CompanionExecutable
    {
        /// <summary>
        /// Where <paramref name="executableName"/> could be, relative to the directory the
        /// running shell was loaded from, in the order to try them. Paths are returned whether
        /// or not they exist.
        /// </summary>
        /// <param name="folderName">
        /// The folder the executable has to itself in a package that gives each shell its own
        /// directory, side by side -- the layout the 8.0.0 and 8.1.0 archives shipped.
        /// </param>
        public static IEnumerable<string> EnumerateCandidatePaths(string baseDirectory, string executableName, string folderName)
        {
            if (string.IsNullOrEmpty(baseDirectory) == true || string.IsNullOrEmpty(executableName) == true)
            {
                yield break;
            }

            // Beside the running shell: what every development build produces, and the layout
            // the release package and the documentation both describe.
            yield return Path.Combine(baseDirectory, executableName);

            // One directory over, for a package that gives each shell a folder of its own.
            if (string.IsNullOrEmpty(folderName) == false)
            {
                var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(baseDirectory));
                if (string.IsNullOrEmpty(parent) == false)
                {
                    yield return Path.Combine(parent, folderName, executableName);
                }
            }
        }

        /// <summary>
        /// The first candidate that actually exists, or <see langword="null"/> when the
        /// executable is not where any supported layout puts it.
        /// </summary>
        public static string Resolve(string baseDirectory, string executableName, string folderName)
        {
            foreach (var candidate in EnumerateCandidatePaths(baseDirectory, executableName, folderName))
            {
                try
                {
                    if (File.Exists(candidate) == true)
                    {
                        return candidate;
                    }
                }
                catch (Exception)
                {
                    // An unreadable candidate is simply not the one; keep looking.
                }
            }

            return null;
        }

        /// <summary>
        /// Start information for an already-resolved, absolute executable path: no shell
        /// execution, and a working directory of the executable's own folder, so the start is
        /// the same wherever the caller itself happened to be started from. Arguments travel as
        /// a list rather than a command-line string, so nothing is quoted or re-parsed on the
        /// way across.
        /// </summary>
        public static ProcessStartInfo CreateStartInfo(string executablePath, params string[] arguments)
        {
            if (string.IsNullOrEmpty(executablePath) == true)
            {
                throw new ArgumentNullException(nameof(executablePath));
            }

            ProcessStartInfo startInfo = new(executablePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executablePath),
            };

            foreach (var argument in arguments ?? Array.Empty<string>())
            {
                startInfo.ArgumentList.Add(argument);
            }

            return startInfo;
        }
    }
}
