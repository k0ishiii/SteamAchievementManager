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

using System.Runtime.InteropServices;

namespace SAM.API.Types
{
    /// <summary>
    /// <c>PersonaStateChange_t</c> (callback 304), laid out as Steam lays it out on Windows: a plain
    /// 64-bit steam id at 0, the change flags at 8, padded to 16.
    /// </summary>
    /// <remarks>
    /// Source: <c>isteamfriends.h</c> of Steamworks SDK 1.61 and <c>steam_api.json</c>; Proton 10.0's
    /// <c>steamclient_structs_generated.h</c> gives the same layout under <c>#pragma pack(push, 8)</c>.
    /// Unlike a <c>CSteamID</c>, the id here is a <c>uint64</c>, so it is 8-aligned either way.
    /// </remarks>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct PersonaStateChange
    {
        /// <summary><c>k_EPersonaChangeName</c>: the persona name changed.</summary>
        public const int NameChanged = 0x0001;

        /// <summary><c>k_EPersonaChangeAvatar</c>: the avatar changed.</summary>
        public const int AvatarChanged = 0x0040;

        [FieldOffset(0)]
        public ulong SteamId;

        [FieldOffset(8)]
        public int ChangeFlags;
    }
}
