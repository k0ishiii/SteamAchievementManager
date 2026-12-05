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
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SAM.UI.Interop
{
    /// <summary>
    /// The work area of the monitor a window is on: the monitor less the taskbar and any docked
    /// bars, in the units the window's own position and size are in.
    /// </summary>
    internal static class MonitorWorkArea
    {
        private const int _MonitorDefaultToNearest = 2;

        /// <summary>
        /// The work area of the monitor <paramref name="window"/> is on, or
        /// <see cref="Rect.Empty"/> while it has no handle or when Windows cannot say.
        /// </summary>
        public static Rect Of(Window window)
        {
            ArgumentNullException.ThrowIfNull(window);

            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return Rect.Empty;
            }

            var monitor = MonitorFromWindow(handle, _MonitorDefaultToNearest);
            MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || GetMonitorInfo(monitor, ref info) == false)
            {
                return Rect.Empty;
            }

            // Windows answers in device pixels. The window's scale turns them into the
            // device-independent units its Left, Top, Width and Height are in.
            var dpi = VisualTreeHelper.GetDpi(window);
            return new Rect(
                info.WorkArea.Left / dpi.DpiScaleX,
                info.WorkArea.Top / dpi.DpiScaleY,
                (info.WorkArea.Right - info.WorkArea.Left) / dpi.DpiScaleX,
                (info.WorkArea.Bottom - info.WorkArea.Top) / dpi.DpiScaleY);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect WorkArea;
            public int Flags;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    }
}
