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

namespace SAM.Core.Steam
{
    /// <summary>
    /// An account's avatar as Steam handed it over: whose it is, its size, and its pixels as 32-bit BGRA
    /// with straight alpha, the layout WPF's <c>Bgra32</c> format reads. Immutable, held in memory only.
    /// </summary>
    public sealed class AccountAvatar
    {
        /// <summary>
        /// The widest or tallest image accepted. Steam's avatars are 32, 64 and 184 pixels square; a size
        /// past this is not an avatar, and refusing it bounds what a bad answer can make SAM allocate.
        /// </summary>
        public const int MaximumSide = 256;

        private readonly byte[] _Pixels;

        private AccountAvatar(ulong steamId, int width, int height, byte[] pixels)
        {
            this.SteamId = steamId;
            this.Width = width;
            this.Height = height;
            this._Pixels = pixels;
        }

        /// <summary>The SteamID64 of the account this avatar belongs to.</summary>
        public ulong SteamId { get; }

        public int Width { get; }

        public int Height { get; }

        /// <summary>Bytes per row of <see cref="CopyPixels"/>.</summary>
        public int Stride => this.Width * 4;

        /// <summary>A copy of the pixels, BGRA, row by row from the top.</summary>
        public byte[] CopyPixels()
        {
            return (byte[])this._Pixels.Clone();
        }

        /// <summary>Whether a width and height are ones a Steam avatar can have.</summary>
        public static bool IsValidSize(int width, int height)
        {
            return width > 0 && height > 0 && width <= MaximumSide && height <= MaximumSide;
        }

        /// <summary>
        /// Builds an avatar from the RGBA bytes <c>ISteamUtils::GetImageRGBA</c> fills, or returns
        /// <see langword="null"/> when the owner, the size or the buffer could not belong to a real avatar.
        /// The bytes are copied, so the caller's buffer can be reused.
        /// </summary>
        public static AccountAvatar FromRgba(ulong steamId, int width, int height, byte[] rgba)
        {
            if (steamId == 0 || IsValidSize(width, height) == false || rgba == null || rgba.Length != width * height * 4)
            {
                return null;
            }

            var bgra = new byte[rgba.Length];
            for (var i = 0; i < rgba.Length; i += 4)
            {
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = rgba[i + 3];
            }

            return new AccountAvatar(steamId, width, height, bgra);
        }
    }
}
