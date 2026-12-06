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

namespace SAM.Core.Steam
{
    /// <summary>What asking Steam for an account's avatar came back with.</summary>
    public enum AvatarReadStatus
    {
        /// <summary>
        /// Steam answered with a handle, size or image that could not be read. First, so that a default
        /// <see cref="AvatarRead"/> never claims an avatar.
        /// </summary>
        Invalid,

        /// <summary>The avatar was read; <see cref="AvatarRead.Avatar"/> holds it.</summary>
        Ready,

        /// <summary>Steam is still fetching the image and will say when it has it.</summary>
        Loading,

        /// <summary>Steam reports that the account has no avatar.</summary>
        None,

        /// <summary>This Steam client offers no avatar reads.</summary>
        Unavailable,
    }

    /// <summary>The result of one avatar read: its status, and the avatar when it is <see cref="AvatarReadStatus.Ready"/>.</summary>
    public readonly struct AvatarRead
    {
        public AvatarRead(AvatarReadStatus status, AccountAvatar avatar)
        {
            this.Status = status;
            this.Avatar = status == AvatarReadStatus.Ready ? avatar : null;
        }

        public AvatarReadStatus Status { get; }

        public AccountAvatar Avatar { get; }

        public static AvatarRead Of(AccountAvatar avatar)
        {
            return avatar == null
                ? new(AvatarReadStatus.Invalid, null)
                : new(AvatarReadStatus.Ready, avatar);
        }

        public static AvatarRead WithStatus(AvatarReadStatus status)
        {
            return new(status == AvatarReadStatus.Ready ? AvatarReadStatus.Invalid : status, null);
        }
    }
}
