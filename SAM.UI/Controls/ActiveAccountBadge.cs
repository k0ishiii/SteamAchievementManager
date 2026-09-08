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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SAM.Core.IO;
using SAM.Core.Net;

namespace SAM.UI.Controls
{
    /// <summary>
    /// A small, quiet chip that names the Steam account SAM is currently talking to -- so a
    /// user who signed into a different account than they meant to notices immediately,
    /// rather than after editing the wrong library. Shared by both shells so the two never
    /// drift from each other; its template lives in Controls.xaml.
    /// </summary>
    public class ActiveAccountBadge : Control
    {
        private const int _DecodePixelWidth = 64;

        /// <summary>
        /// The largest avatar file worth reading. A Steam avatar is a small square image -- the
        /// full-size variant is measured in kilobytes -- so this is orders of magnitude more
        /// than a real one needs, and exists only so that whatever the resolved path turns out
        /// to point at cannot be pulled into memory wholesale.
        /// </summary>
        private const long _MaximumAvatarBytes = 8L * 1024 * 1024;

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

        /// <summary>The persona name, or a formatted SteamID64 when the name is not known.</summary>
        public string DisplayName
        {
            get => (string)this.GetValue(DisplayNameProperty);
            set => this.SetValue(DisplayNameProperty, value);
        }

        public static readonly DependencyProperty SteamIdTextProperty = DependencyProperty.Register(
            nameof(SteamIdText),
            typeof(string),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null));

        public string SteamIdText
        {
            get => (string)this.GetValue(SteamIdTextProperty);
            set => this.SetValue(SteamIdTextProperty, value);
        }

        public static readonly DependencyProperty AvatarFilePathProperty = DependencyProperty.Register(
            nameof(AvatarFilePath),
            typeof(string),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null, OnAvatarSourceChanged));

        /// <summary>Path to a locally-cached avatar image to render, tried before <see cref="AvatarFallbackUri"/>.</summary>
        public string AvatarFilePath
        {
            get => (string)this.GetValue(AvatarFilePathProperty);
            set => this.SetValue(AvatarFilePathProperty, value);
        }

        public static readonly DependencyProperty AvatarFallbackUriProperty = DependencyProperty.Register(
            nameof(AvatarFallbackUri),
            typeof(Uri),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null, OnAvatarSourceChanged));

        /// <summary>
        /// A CDN address to download the avatar from if <see cref="AvatarFilePath"/> does not
        /// resolve to a real, decodable file. Only ever fetched as a last resort; missing or
        /// unreachable is treated exactly like a missing local file, falling back to the plain
        /// user glyph.
        /// </summary>
        public Uri AvatarFallbackUri
        {
            get => (Uri)this.GetValue(AvatarFallbackUriProperty);
            set => this.SetValue(AvatarFallbackUriProperty, value);
        }

        private static readonly DependencyPropertyKey AvatarImageSourcePropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(AvatarImageSource),
            typeof(ImageSource),
            typeof(ActiveAccountBadge),
            new PropertyMetadata(null));

        public static readonly DependencyProperty AvatarImageSourceProperty = AvatarImageSourcePropertyKey.DependencyProperty;

        /// <summary>
        /// The decoded avatar, once loading finishes -- null before that resolves, or
        /// whenever there is nothing to show, so the template's fallback glyph shows through.
        /// </summary>
        public ImageSource AvatarImageSource
        {
            get => (ImageSource)this.GetValue(AvatarImageSourceProperty);
            private set => this.SetValue(AvatarImageSourcePropertyKey, value);
        }

        /// <summary>
        /// Distinguishes the load a path change just started from whichever one was already
        /// in flight, so a stale background decode can never overwrite a newer path's result
        /// after the fact.
        /// </summary>
        private int _LoadToken;

        private static void OnAvatarSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((ActiveAccountBadge)d).BeginLoadAvatar();
        }

        /// <summary>
        /// Tries the local file first, and only reaches for <see cref="AvatarFallbackUri"/> --
        /// a network fetch -- once that comes back with nothing to show. Reads both properties
        /// up front rather than from whichever one just changed, since either can supply what
        /// the other is missing.
        /// </summary>
        private void BeginLoadAvatar()
        {
            var token = ++this._LoadToken;
            this.AvatarImageSource = null;

            var path = this.AvatarFilePath;
            var fallbackUri = this.AvatarFallbackUri;

            if (string.IsNullOrEmpty(path) == true && fallbackUri == null)
            {
                return;
            }

            var dispatcher = this.Dispatcher;
            Task.Run(async () =>
            {
                var decoded = await TryDecodeLocalAsync(path).ConfigureAwait(false);
                if (decoded == null && fallbackUri != null)
                {
                    decoded = await TryDecodeRemoteAsync(fallbackUri).ConfigureAwait(false);
                }

                if (decoded == null)
                {
                    return;
                }

                // Invoke rather than BeginInvoke: this background thread has nothing left to
                // do once the result is handed off, so there is no reason not to simply wait
                // for the marshal to land instead of firing it and moving on.
                dispatcher.Invoke(new Action(() =>
                {
                    // A newer source may have started loading (or cleared this one) while the
                    // decode above was in flight; only the most recent request may still win.
                    if (token == this._LoadToken)
                    {
                        this.AvatarImageSource = decoded;
                    }
                }));
            });
        }

        /// <summary>
        /// Decodes a local file, off whatever thread calls it. Never throws: a missing file,
        /// an unreadable one, or anything the imaging pipeline rejects all simply mean there is
        /// no avatar to show here, and the caller falls back to <see cref="AvatarFallbackUri"/>.
        /// </summary>
        private static async Task<BitmapImage> TryDecodeLocalAsync(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) == true)
                {
                    return null;
                }

                // Bounded, and through the same reader every other file read in this project
                // goes through. The path is derived from a file this application does not write,
                // so an unbounded ReadAllBytes here was the one read in the codebase that could
                // be pointed at an arbitrary file and asked to pull all of it into a 32-bit
                // process. The reader also reports a missing file as no data, which removes the
                // separate Exists check and the gap between it and the open.
                var bytes = await AsyncFile
                    .TryReadAllBytesAsync(path, _MaximumAvatarBytes, CancellationToken.None)
                    .ConfigureAwait(false);

                return bytes == null ? null : DecodeBytes(bytes);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Downloads and decodes the avatar from Steam's CDN, through the single shared
        /// <see cref="HttpDownloader"/> the whole application already uses. Never throws: a
        /// timeout, a missing image, or anything the imaging pipeline rejects all simply mean
        /// there is no avatar to show, and the caller keeps its own placeholder glyph.
        /// </summary>
        private static async Task<BitmapImage> TryDecodeRemoteAsync(Uri uri)
        {
            try
            {
                var result = await HttpDownloader.TryGetBytesAsync(uri, CancellationToken.None).ConfigureAwait(false);
                return result.Data == null ? null : DecodeBytes(result.Data);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Decodes a small, frozen (so it can cross back to the UI thread) bitmap from raw
        /// image bytes, shared by both the local and CDN paths so each gets the same
        /// memory-bounded, lock-free decode.
        /// </summary>
        private static BitmapImage DecodeBytes(byte[] bytes)
        {
            try
            {
                using MemoryStream stream = new(bytes);

                BitmapImage image = new();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = _DecodePixelWidth;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
