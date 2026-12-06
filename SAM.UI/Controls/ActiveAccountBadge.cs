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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SAM.Core.Steam;

namespace SAM.UI.Controls
{
    /// <summary>
    /// A small, quiet chip that names the Steam account SAM is talking to, with that account's own
    /// avatar, so a user signed in to another account than they meant notices at once. Shared by both
    /// shells; its template lives in Controls.xaml.
    /// </summary>
    /// <remarks>
    /// The avatar is the pixel data Steam handed over for the signed-in account
    /// (<see cref="SAM.Core.ViewModels.SteamAccountViewModel"/>): no file, no download, no decoder. Without
    /// one the template shows a plain glyph, never a stand-in picture.
    /// </remarks>
    public class ActiveAccountBadge : Control
    {
        static ActiveAccountBadge()
        {
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(ActiveAccountBadge),
                new FrameworkPropertyMetadata(typeof(ActiveAccountBadge)));
        }

        public static readonly DependencyProperty DisplayNameProperty = DependencyProperty.Register(
            nameof(DisplayName),
            typeof(string),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null));

        /// <summary>The persona name, the SteamID64 when the name is not known, or why there is no account.</summary>
        public string DisplayName
        {
            get => (string)this.GetValue(DisplayNameProperty);
            set => this.SetValue(DisplayNameProperty, value);
        }

        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
            nameof(Description),
            typeof(string),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null));

        /// <summary>One sentence about the account and its state, for the tooltip and screen readers.</summary>
        public string Description
        {
            get => (string)this.GetValue(DescriptionProperty);
            set => this.SetValue(DescriptionProperty, value);
        }

        public static readonly DependencyProperty NeedsAttentionProperty = DependencyProperty.Register(
            nameof(NeedsAttention),
            typeof(bool),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(false));

        /// <summary>Whether the chip stands for no usable account: signed out, another account, or no Steam.</summary>
        public bool NeedsAttention
        {
            get => (bool)this.GetValue(NeedsAttentionProperty);
            set => this.SetValue(NeedsAttentionProperty, value);
        }

        public static readonly DependencyProperty AvatarProperty = DependencyProperty.Register(
            nameof(Avatar),
            typeof(AccountAvatar),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null, OnAvatarChanged));

        /// <summary>The account's avatar as Steam handed it over, or <see langword="null"/> for the plain glyph.</summary>
        public AccountAvatar Avatar
        {
            get => (AccountAvatar)this.GetValue(AvatarProperty);
            set => this.SetValue(AvatarProperty, value);
        }

        private static readonly DependencyPropertyKey AvatarImageSourcePropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(AvatarImageSource),
            typeof(ImageSource),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null));

        public static readonly DependencyProperty AvatarImageSourceProperty = AvatarImageSourcePropertyKey.DependencyProperty;

        /// <summary>
        /// <see cref="Avatar"/> as an image, built the moment it is set, or <see langword="null"/> whenever
        /// there is none, so the template's glyph shows through. It never outlives the avatar it was built
        /// from: a new value, or none, replaces it in the same call.
        /// </summary>
        public ImageSource AvatarImageSource
        {
            get => (ImageSource)this.GetValue(AvatarImageSourceProperty);
            private set => this.SetValue(AvatarImageSourcePropertyKey, value);
        }

        private static void OnAvatarChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((ActiveAccountBadge)d).AvatarImageSource = ToImage((AccountAvatar)e.NewValue);
        }

        /// <summary>
        /// Wraps the avatar's BGRA pixels in a frozen bitmap. 64 x 64 at most in practice, so building it on
        /// the UI thread costs microseconds; the template scales it down with high-quality filtering.
        /// </summary>
        internal static BitmapSource ToImage(AccountAvatar avatar)
        {
            if (avatar == null)
            {
                return null;
            }

            var image = BitmapSource.Create(
                avatar.Width,
                avatar.Height,
                96,
                96,
                PixelFormats.Bgra32,
                null,
                avatar.CopyPixels(),
                avatar.Stride);
            image.Freeze();
            return image;
        }
    }
}
