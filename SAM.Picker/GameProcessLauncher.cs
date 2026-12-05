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
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using SAM.Core.IO;

namespace SAM.Picker
{
    /// <summary>Why starting SAM.Game.exe did not happen, in terms the shell can explain.</summary>
    internal enum GameLaunchFailure
    {
        None,
        NotFound,
        PermissionDenied,
        CouldNotStart,
    }

    /// <summary>Starts SAM.Game.exe for a given app id, for the "manage achievements" action.</summary>
    /// <remarks>
    /// The executable is resolved to an absolute path before it is started, rather than being
    /// named and left to the operating system to find. A bare file name is resolved by
    /// <c>CreateProcess</c> against the calling process's own image directory, then the current
    /// working directory, then PATH -- and notably <em>not</em> against
    /// <see cref="ProcessStartInfo.WorkingDirectory"/>, which only sets where the new process
    /// starts. That distinction is what made this fail in the published package: every
    /// development build puts both shells in one folder, so the image-directory lookup happened
    /// to succeed, while the release layout gave each shell a directory of its own and there was
    /// nothing beside the picker to find.
    /// </remarks>
    internal static class GameProcessLauncher
    {
        private const string _GameExecutableName = "SAM.Game.exe";
        private const string _GameFolderName = "SAM.Game";

        /// <summary>ERROR_ACCESS_DENIED, the one Win32 start failure worth naming separately.</summary>
        private const int _ErrorAccessDenied = 5;

        /// <summary>
        /// Where SAM.Game.exe could be, given the directory the picker was loaded from, in the
        /// order they should be tried: beside the picker, then in a sibling SAM.Game folder for
        /// the layout the 8.0.0 archive shipped. Returns paths whether or not they exist; the
        /// caller picks the first that does.
        /// </summary>
        internal static IEnumerable<string> EnumerateCandidatePaths(string baseDirectory)
        {
            return CompanionExecutable.EnumerateCandidatePaths(baseDirectory, _GameExecutableName, _GameFolderName);
        }

        /// <summary>
        /// The first candidate that actually exists, or <see langword="null"/> when the game
        /// shell is not where any supported layout puts it.
        /// </summary>
        internal static string ResolveExecutablePath(string baseDirectory)
        {
            return CompanionExecutable.Resolve(baseDirectory, _GameExecutableName, _GameFolderName);
        }

        /// <summary>
        /// Builds the start info for one app id. Separated from starting it so the shape of the
        /// launch can be asserted without spawning a real process.
        /// </summary>
        /// <remarks>
        /// The app id goes through <see cref="ProcessStartInfo.ArgumentList"/> rather than a
        /// command-line string, so nothing is ever parsed or quoted on the way across: the child
        /// receives exactly one argument, and it is the digits of a <see cref="uint"/> formatted
        /// invariantly. The working directory is set to the game shell's own folder, which is
        /// where its assemblies are, and is deterministic regardless of where the picker was
        /// started from.
        /// </remarks>
        internal static ProcessStartInfo CreateStartInfo(string executablePath, uint appId)
        {
            return CompanionExecutable.CreateStartInfo(executablePath, appId.ToString(CultureInfo.InvariantCulture));
        }

        public static bool TryLaunch(uint appId, out GameLaunchFailure failure)
        {
            var executablePath = ResolveExecutablePath(AppContext.BaseDirectory);
            if (executablePath == null)
            {
                Debug.WriteLine($"SAM.Game.exe not found from base directory '{AppContext.BaseDirectory}'.");
                failure = GameLaunchFailure.NotFound;
                return false;
            }

            try
            {
                // Nothing here waits on the game window or reads its exit code, so the handle
                // Start returns is released straight away rather than one per launch being left
                // for the finalizer.
                Process.Start(CreateStartInfo(executablePath, appId))?.Dispose();
                failure = GameLaunchFailure.None;
                return true;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == _ErrorAccessDenied)
            {
                Debug.WriteLine($"Access denied starting '{executablePath}': {e.Message}");
                failure = GameLaunchFailure.PermissionDenied;
                return false;
            }
            catch (Win32Exception e)
            {
                Debug.WriteLine($"Could not start '{executablePath}': {e.Message}");
                failure = GameLaunchFailure.CouldNotStart;
                return false;
            }
            catch (IOException e)
            {
                Debug.WriteLine($"Could not start '{executablePath}': {e.Message}");
                failure = GameLaunchFailure.CouldNotStart;
                return false;
            }
        }
    }
}
