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
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using SAM.Core.IO;

namespace SAM.Game
{
    /// <summary>Why starting SAM.Picker.exe did not happen, in terms the shell can explain.</summary>
    internal enum PickerLaunchFailure
    {
        None,
        NotFound,
        CouldNotStart,
    }

    /// <summary>
    /// Starts SAM.Picker.exe, for when the manager is run on its own with no game to open.
    /// </summary>
    /// <remarks>
    /// The mirror image of the picker's own launcher, and resolved the same way: to an absolute
    /// path, through <see cref="CompanionExecutable"/>, before anything is started. This used to
    /// name <c>SAM.Picker.exe</c> bare and leave Windows to find it, which searches the current
    /// working directory and <c>PATH</c> once the manager's own folder comes up empty -- exactly
    /// what happens in the per-shell-folder layout the 8.0.0 and 8.1.0 archives shipped. Whatever
    /// file of that name sat in the directory the manager was started from would have run instead.
    /// </remarks>
    internal static class PickerProcessLauncher
    {
        private const string _PickerExecutableName = "SAM.Picker.exe";
        private const string _PickerFolderName = "SAM.Picker";

        /// <summary>
        /// The picker beside the manager, or in a sibling SAM.Picker folder, or
        /// <see langword="null"/> when it is in neither.
        /// </summary>
        internal static string ResolveExecutablePath(string baseDirectory)
        {
            return CompanionExecutable.Resolve(baseDirectory, _PickerExecutableName, _PickerFolderName);
        }

        /// <summary>
        /// The start info for the picker. Separated from starting it so the shape of the launch
        /// can be asserted without spawning a real process.
        /// </summary>
        internal static ProcessStartInfo CreateStartInfo(string executablePath)
        {
            return CompanionExecutable.CreateStartInfo(executablePath);
        }

        public static bool TryLaunch(out PickerLaunchFailure failure)
        {
            var executablePath = ResolveExecutablePath(AppContext.BaseDirectory);
            if (executablePath == null)
            {
                Debug.WriteLine($"SAM.Picker.exe not found from base directory '{AppContext.BaseDirectory}'.");
                failure = PickerLaunchFailure.NotFound;
                return false;
            }

            try
            {
                // Nothing here waits on the picker or reads its exit code, so the handle Start
                // returns is released straight away rather than left for the finalizer.
                Process.Start(CreateStartInfo(executablePath))?.Dispose();
                failure = PickerLaunchFailure.None;
                return true;
            }
            catch (Win32Exception e)
            {
                Debug.WriteLine($"Could not start '{executablePath}': {e.Message}");
                failure = PickerLaunchFailure.CouldNotStart;
                return false;
            }
            catch (IOException e)
            {
                Debug.WriteLine($"Could not start '{executablePath}': {e.Message}");
                failure = PickerLaunchFailure.CouldNotStart;
                return false;
            }
        }
    }
}
