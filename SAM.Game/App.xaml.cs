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
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using SAM.Core.Net;
using SAM.Core.Steam;
using SAM.Core.ViewModels;
using SAM.UI;

namespace SAM.Game
{
    public partial class App : Application
    {
        private API.Client _SteamClient;
        private SteamStatsService _SteamStats;
        private GameInstanceGuard _InstanceGuard;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            SAM.UI.CrashGuard.Install(this, "Steam Achievement Manager");

            if (e.Args.Length == 0)
            {
                // Launched on its own: hand over to the picker rather than showing an empty
                // manager, which is what the shortcut in the release archive relies on.
                this.StartPicker();
                this.Shutdown();
                return;
            }

            // Zero parses, but it is not an app: initialising against it skips the app id check
            // entirely and opens a manager for no game at all.
            if (uint.TryParse(e.Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var appId) == false ||
                appId == 0)
            {
                this.Fail("Could not parse application ID from command line argument.");
                return;
            }

            // One window per game, decided before anything connects to Steam: a second window
            // would take the first one's store verdicts for its own (see GameInstanceGuard).
            IntPtr existing;
            try
            {
                this._InstanceGuard = GameInstanceGuard.ClaimOrFind(appId, TimeSpan.FromSeconds(5), out existing);
            }
            catch (Exception ex)
            {
                // Whether the game is free could not even be told. Opening it anyway is the one
                // case the claim exists to prevent, so this launch stops -- here, with a message,
                // because an exception left to the crash guard keeps a process with no window.
                this.Fail(DescribeClaimFailure(ex));
                return;
            }

            if (this._InstanceGuard == null)
            {
                if (existing != IntPtr.Zero)
                {
                    GameInstanceGuard.BringForward(existing);
                }
                else
                {
                    MessageBox.Show(
                        "This game is already open, or still opening, in another Steam Achievement Manager window.",
                        "Steam Achievement Manager",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                this.Shutdown();
                return;
            }

            if (IsRunningFromSteamDirectory() == true)
            {
                this.Fail("This tool declines to being run from the Steam directory.");
                return;
            }

            this._SteamClient = new();
            this._SteamClient.CallbackFaulted += OnCallbackFaulted;
            try
            {
                this._SteamClient.Initialize(appId);
            }
            catch (API.ClientInitializeException ex)
            {
                this.Fail(DescribeInitializeFailure(ex));
                return;
            }
            catch (Exception ex)
            {
                // Anything else the interop layer throws. Left to escape, it reached the crash
                // guard, which marks a dispatcher exception handled so the application can carry
                // on -- except that here there was nothing to carry on with: no window was ever
                // opened, so the process lingered invisibly, still holding its Steam pipe.
                this.Fail(DescribeUnexpectedFailure(ex));
                return;
            }

            try
            {
                this._SteamStats = new(this._SteamClient, appId);

                // The stats are asked for before the window is built, which takes most of a start, so
                // Steam is answering meanwhile. Its answer is delivered by the window's callback pump,
                // so nothing reaches the view model before there is a window to show it in.
                AchievementManagerViewModel manager = new(this._SteamStats, new MessageBoxDialogService());
                manager.BeginLoad();

                MainWindow window = new(manager);
                this.MainWindow = window;
                window.Show();

                // Marked once it is up, for a second launch of this game to find and bring
                // forward; the mark comes off as the window goes.
                var handle = new WindowInteropHelper(window).Handle;
                GameInstanceGuard.Tag(handle, appId);
                window.Closed += (_, _) => GameInstanceGuard.Untag(handle);
            }
            catch (Exception ex)
            {
                // The same reasoning: a failure before the window is up must end the process,
                // not leave it running without one.
                this.Fail(DescribeUnexpectedFailure(ex));
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            HttpDownloader.Shutdown();

            // Unhook from the pipe before releasing it, so nothing is left registered to
            // receive an event against a client that is going away.
            this._SteamStats?.Dispose();
            this._SteamStats = null;

            if (this._SteamClient != null)
            {
                this._SteamClient.CallbackFaulted -= OnCallbackFaulted;
            }
            this._SteamClient?.Dispose();
            this._SteamClient = null;

            // Last, so the game is not free for another window until this one has let go of
            // Steam entirely.
            this._InstanceGuard?.Dispose();
            this._InstanceGuard = null;

            base.OnExit(e);
        }

        /// <summary>
        /// A callback subscriber threw. The pump isolated it and kept running, so this is
        /// purely a report -- without it, the fault would otherwise vanish with no trace.
        /// </summary>
        private static void OnCallbackFaulted(Exception exception)
        {
            SAM.UI.CrashGuard.ReportCallbackFault(exception);
        }

        private static string DescribeInitializeFailure(API.ClientInitializeException exception)
        {
            if (exception.Failure == API.ClientInitializeFailure.ConnectToGlobalUser)
            {
                return "Steam is not running. Please start Steam then run this tool again.\n\n" +
                       "If you have the game through Family Share, the game may be locked due to\n" +
                       "the Family Share account actively playing a game.\n\n" +
                       "(" + exception.Message + ")";
            }

            if (exception.Failure == API.ClientInitializeFailure.GetInterface)
            {
                return "Steam is running, but did not provide everything this tool needs from it. " +
                       "Make sure Steam is up to date, then run this tool again.\n\n" +
                       "(" + exception.Message + ")";
            }

            return string.IsNullOrEmpty(exception.Message) == true
                ? "Steam is not running. Please start Steam then run this tool again."
                : "Steam is not running. Please start Steam then run this tool again.\n\n(" + exception.Message + ")";
        }

        private static string DescribeClaimFailure(Exception exception)
        {
            return "Steam Achievement Manager could not make sure this game is not already open in another " +
                   "window, so it did not open it. Close any other Steam Achievement Manager windows, then " +
                   "try again.\n\n" +
                   "(" + exception.GetType().Name + ": " + exception.Message + ")";
        }

        private static string DescribeUnexpectedFailure(Exception exception)
        {
            return "Steam Achievement Manager could not start because of an unexpected error. " +
                   "Make sure Steam is running and up to date, then run this tool again.\n\n" +
                   "(" + exception.GetType().Name + ": " + exception.Message + ")";
        }

        private static bool IsRunningFromSteamDirectory()
        {
            var installPath = API.Steam.GetInstallPath();
            if (string.IsNullOrEmpty(installPath) == true)
            {
                return false;
            }

            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)),
                StringComparison.OrdinalIgnoreCase);
        }

        private void StartPicker()
        {
            if (PickerProcessLauncher.TryLaunch(out var failure) == true)
            {
                return;
            }

            MessageBox.Show(
                failure == PickerLaunchFailure.NotFound
                    ? "Could not find SAM.Picker.exe. Extract the whole download and keep its files together, " +
                      "then run SAM.Picker.exe."
                    : "SAM.Picker.exe could not be started. Check that the .NET 10 Desktop Runtime (x86) is installed.",
                "Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        private void Fail(string message)
        {
            MessageBox.Show(message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            this.Shutdown(1);
        }
    }
}
