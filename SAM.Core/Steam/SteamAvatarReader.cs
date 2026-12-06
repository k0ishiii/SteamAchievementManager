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
    /// The read sequence for an avatar, kept apart from the native calls so it can be tested without
    /// Steam: the image handle from <c>ISteamFriends::GetMediumFriendAvatar</c>, then its size and RGBA
    /// pixels from <c>ISteamUtils::GetImageSize</c> and <c>GetImageRGBA</c>.
    /// </summary>
    public static class SteamAvatarReader
    {
        public delegate bool ImageSizeReader(int image, out int width, out int height);

        public delegate bool ImageRgbaReader(int image, byte[] buffer);

        /// <summary>
        /// Reads the avatar of <paramref name="steamId"/>. Steam documents two special handles: 0 for an
        /// account without an avatar and -1 while it is still fetching one (it posts
        /// <c>AvatarImageLoaded_t</c> when done). Any other negative handle, a size no avatar has, or a
        /// failed pixel read is <see cref="AvatarReadStatus.Invalid"/>; nothing larger than
        /// <see cref="AccountAvatar.MaximumSide"/> square is ever allocated.
        /// </summary>
        public static AvatarRead Read(
            ulong steamId,
            Func<ulong, int> getImage,
            ImageSizeReader getSize,
            ImageRgbaReader getRgba)
        {
            if (getImage == null || getSize == null || getRgba == null)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Unavailable);
            }

            if (steamId == 0)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Invalid);
            }

            var image = getImage(steamId);
            if (image == -1)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Loading);
            }

            if (image == 0)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.None);
            }

            if (image < 0)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Invalid);
            }

            if (getSize(image, out var width, out var height) == false ||
                AccountAvatar.IsValidSize(width, height) == false)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Invalid);
            }

            var rgba = new byte[width * height * 4];
            if (getRgba(image, rgba) == false)
            {
                return AvatarRead.WithStatus(AvatarReadStatus.Invalid);
            }

            return AvatarRead.Of(AccountAvatar.FromRgba(steamId, width, height, rgba));
        }
    }
}
