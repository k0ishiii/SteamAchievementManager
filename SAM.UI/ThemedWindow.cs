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
using System.Windows;
using System.Windows.Media;
using TextOptions = System.Windows.Media.TextOptions;
using SAM.UI.Interop;

namespace SAM.UI
{
    /// <summary>
    /// Base window that paints itself from the theme and darkens its native frame.
    /// </summary>
    public class ThemedWindow : Window
    {
        public ThemedWindow()
        {
            this.Background = Resolve("Brush.Bg.Base", Brushes.Black);
            this.Foreground = Resolve("Brush.Text.Primary", Brushes.White);
            this.FontFamily = ResolveFont("Font.Ui");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            this.UseLayoutRounding = true;
            this.SnapsToDevicePixels = true;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            this.FitToWorkArea();

            DarkTitleBar.Apply(
                this,
                ResolveColor("Color.Bg.Surface", Colors.Black),
                ResolveColor("Color.Border.Subtle", Colors.Black),
                ResolveColor("Color.Text.Primary", Colors.White));
        }

        /// <summary>
        /// Keeps a window the application centres on screen inside the work area of its monitor.
        /// </summary>
        /// <remarks>
        /// By now WPF has centred the window on the monitor under the mouse, without asking whether
        /// it fits: a window taller than the work area opened with its title bar above the top of
        /// the screen, out of reach. A 1080p display at 150 % scaling leaves about 1280 by 688
        /// units, less than either shell asks for. Such a window is shrunk to the work area, never
        /// below its minimum size, and centred again; when even its minimum size does not fit, it
        /// is put against the top of the work area so the title bar stays on screen. A window
        /// placed by hand, or sized to its content, is left as it is.
        /// </remarks>
        private void FitToWorkArea()
        {
            if (this.WindowStartupLocation != WindowStartupLocation.CenterScreen ||
                this.WindowState != WindowState.Normal ||
                double.IsNaN(this.Width) == true ||
                double.IsNaN(this.Height) == true)
            {
                return;
            }

            var workArea = MonitorWorkArea.Of(this);
            if (workArea.IsEmpty == true ||
                (this.Width <= workArea.Width && this.Height <= workArea.Height))
            {
                return;
            }

            var width = Math.Max(this.MinWidth, Math.Min(this.Width, workArea.Width));
            var height = Math.Max(this.MinHeight, Math.Min(this.Height, workArea.Height));
            this.Width = width;
            this.Height = height;
            this.Left = workArea.Left + Math.Max(0, (workArea.Width - width) / 2);
            this.Top = workArea.Top + Math.Max(0, (workArea.Height - height) / 2);
        }

        private static Brush Resolve(string key, Brush fallback)
        {
            return Application.Current?.TryFindResource(key) as Brush ?? fallback;
        }

        private static Color ResolveColor(string key, Color fallback)
        {
            var resource = Application.Current?.TryFindResource(key);
            return resource is Color color ? color : fallback;
        }

        private static FontFamily ResolveFont(string key)
        {
            return Application.Current?.TryFindResource(key) as FontFamily ?? new FontFamily("Segoe UI");
        }
    }
}
