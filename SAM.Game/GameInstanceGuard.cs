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
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace SAM.Game
{
    /// <summary>
    /// Keeps one manager window per game. A second launch for a game that already has a window
    /// brings that window forward instead of opening another.
    /// </summary>
    /// <remarks>
    /// Two windows on one game cannot be kept apart. Steam sends the verdict on a store to every
    /// connection open on the game, with nothing in it but the app id, and every connection shares
    /// one local copy of the game's values (both confirmed against Steam on Spacewar; see
    /// docs/engineering/STEAM_INTEGRATION.md). A second window would take the first window's
    /// verdicts for answers to its own stores, and show values the first has already changed.
    /// The picker's own three-second guard only absorbs a double-click.
    /// </remarks>
    internal sealed class GameInstanceGuard : IDisposable
    {
        /// <summary>The window property naming the game a manager window belongs to.</summary>
        private const string _WindowProperty = "SteamAchievementManager.Game.AppId";

        private Mutex _Mutex;

        private GameInstanceGuard(Mutex mutex)
        {
            this._Mutex = mutex;
        }

        /// <summary>
        /// Named per logon session (Local), so another user signed in to the same machine, with
        /// a Steam of their own, is not turned away.
        /// </summary>
        internal static string MutexName(uint appId)
        {
            return string.Create(CultureInfo.InvariantCulture, $@"Local\SteamAchievementManager.Game.{appId}");
        }

        /// <summary>
        /// Claims <paramref name="appId"/> for this process, or returns <see langword="null"/> when
        /// another manager window already has it, including one this process may not open, such
        /// as a manager running as administrator.
        /// </summary>
        /// <exception cref="WaitHandleCannotBeOpenedException">
        /// Something other than a manager holds the name. Thrown rather than taken for a free game,
        /// so that no window opens without the claim.
        /// </exception>
        public static GameInstanceGuard TryClaim(uint appId)
        {
            Mutex mutex;
            bool createdNew;
            try
            {
                mutex = new Mutex(true, MutexName(appId), out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                // The claim exists, but this process may not open it: a manager running as
                // administrator holds a claim that one running without cannot touch.
                return null;
            }

            if (createdNew == false)
            {
                mutex.Dispose();
                return null;
            }

            return new GameInstanceGuard(mutex);
        }

        /// <summary>
        /// Claims <paramref name="appId"/> for this process or, when another manager has it,
        /// finds that manager's window. A window is tagged only once it is up, so a launch that
        /// follows the first closely waits up to <paramref name="wait"/> for it, trying the claim
        /// again meanwhile: a manager that goes away during the wait, closing or failing to
        /// start, leaves the game to this launch rather than to nobody.
        /// </summary>
        /// <param name="appId">The game.</param>
        /// <param name="wait">How long to wait for the other manager's window.</param>
        /// <param name="window">
        /// When another manager has the game, its window, or <see cref="IntPtr.Zero"/> when none
        /// came up in time.
        /// </param>
        /// <returns>The claim, or <see langword="null"/> when another manager has the game.</returns>
        /// <exception cref="WaitHandleCannotBeOpenedException">As for <see cref="TryClaim"/>.</exception>
        public static GameInstanceGuard ClaimOrFind(uint appId, TimeSpan wait, out IntPtr window)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                var guard = TryClaim(appId);
                if (guard != null)
                {
                    window = IntPtr.Zero;
                    return guard;
                }

                window = FindWindow(appId);
                if (window != IntPtr.Zero || clock.Elapsed >= wait)
                {
                    return null;
                }

                Thread.Sleep(100);
            }
        }

        /// <summary>Marks <paramref name="window"/> as the one managing <paramref name="appId"/>.</summary>
        public static void Tag(IntPtr window, uint appId)
        {
            if (window != IntPtr.Zero)
            {
                NativeMethods.SetProp(window, _WindowProperty, new IntPtr(unchecked((int)appId)));
            }
        }

        /// <summary>
        /// Takes the mark off again. Windows asks for every property to be removed before its
        /// window is gone, and a window being destroyed still accepts this.
        /// </summary>
        public static void Untag(IntPtr window)
        {
            if (window != IntPtr.Zero)
            {
                NativeMethods.RemoveProp(window, _WindowProperty);
            }
        }

        /// <summary>
        /// The top-level window another manager tagged for <paramref name="appId"/>, or
        /// <see cref="IntPtr.Zero"/> when there is none.
        /// </summary>
        internal static IntPtr FindWindow(uint appId)
        {
            var wanted = new IntPtr(unchecked((int)appId));
            var found = IntPtr.Zero;
            NativeMethods.EnumWindows(
                (window, _) =>
                {
                    if (NativeMethods.GetProp(window, _WindowProperty) == wanted)
                    {
                        found = window;
                        return false;
                    }

                    return true;
                },
                IntPtr.Zero);
            return found;
        }

        /// <summary>Brings <paramref name="window"/> forward, restoring it first if minimised.</summary>
        public static void BringForward(IntPtr window)
        {
            if (NativeMethods.IsIconic(window) == true)
            {
                // Posted rather than sent, so a manager that has stopped responding cannot hold
                // this launch up with it.
                NativeMethods.ShowWindowAsync(window, NativeMethods.SW_RESTORE);
            }

            NativeMethods.SetForegroundWindow(window);
        }

        public void Dispose()
        {
            var mutex = Interlocked.Exchange(ref this._Mutex, null);
            if (mutex == null)
            {
                return;
            }

            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Released from a thread that does not own it. Closing the handle below still
                // frees the name once this process holds no other.
            }

            mutex.Dispose();
        }

        private static class NativeMethods
        {
            public const int SW_RESTORE = 9;

            [UnmanagedFunctionPointer(CallingConvention.StdCall)]
            public delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

            [DllImport("user32.dll", SetLastError = true)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

            [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetProp(IntPtr window, string name, IntPtr data);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            public static extern IntPtr GetProp(IntPtr window, string name);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            public static extern IntPtr RemoveProp(IntPtr window, string name);

            [DllImport("user32.dll")]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsIconic(IntPtr window);

            [DllImport("user32.dll")]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool ShowWindowAsync(IntPtr window, int command);

            [DllImport("user32.dll")]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetForegroundWindow(IntPtr window);
        }
    }
}
