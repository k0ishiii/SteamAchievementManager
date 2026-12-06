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
using SAM.API.Interfaces;

namespace SAM.API.Wrappers
{
    /// <summary>
    /// The two reads SAM makes of <c>ISteamFriends</c>: the signed-in account's persona name, and the
    /// handle of an account's 64 x 64 avatar, whose pixels <see cref="SteamUtils005"/> reads. Nothing
    /// here writes to the account.
    /// </summary>
    public class SteamFriends017 : NativeWrapper<ISteamFriends017>
    {
        #region GetPersonaName
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate IntPtr NativeGetPersonaName(IntPtr self);

        /// <summary>
        /// The signed-in account's persona name, copied out of Steam's buffer at once (Steam owns it
        /// and may free or reuse it), or <see langword="null"/> when Steam returns no buffer.
        /// </summary>
        public string GetPersonaName()
        {
            var call = this.GetFunction<NativeGetPersonaName>(this.Functions.GetPersonaName);
            var result = call(this.ObjectAddress);
            return NativeStrings.PointerToString(result);
        }
        #endregion

        #region GetMediumFriendAvatar
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate int NativeGetMediumFriendAvatar(IntPtr self, ulong steamId);

        /// <summary>
        /// The image handle of an account's medium (64 x 64) avatar: 0 when the account has none, -1
        /// while Steam is still fetching it (an <c>AvatarImageLoaded_t</c> callback follows), and
        /// otherwise a handle for <see cref="SteamUtils005.GetImageSize"/> and
        /// <see cref="SteamUtils005.GetImageRGBA"/>.
        /// </summary>
        public int GetMediumFriendAvatar(ulong steamId)
        {
            var call = this.GetFunction<NativeGetMediumFriendAvatar>(this.Functions.GetMediumFriendAvatar);
            return call(this.ObjectAddress, steamId);
        }
        #endregion
    }
}
