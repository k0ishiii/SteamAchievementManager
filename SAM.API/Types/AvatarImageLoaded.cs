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
    /// <c>AvatarImageLoaded_t</c> (callback 334), laid out as Steam lays it out on Windows: the steam
    /// id at 0, then the image handle, width and height at 8, 12 and 16; 20 bytes.
    /// </summary>
    /// <remarks>
    /// Source: <c>isteamfriends.h</c> of Steamworks SDK 1.61 and <c>steam_api.json</c>; Proton 10.0's
    /// <c>steamclient_structs_generated.h</c> agrees (<c>CSteamID</c> packed to 1, three <c>int32</c>
    /// after it, no padding).
    /// </remarks>
    [StructLayout(LayoutKind.Explicit, Size = 20)]
    public struct AvatarImageLoaded
    {
        [FieldOffset(0)]
        public ulong SteamId;

        [FieldOffset(8)]
        public int Image;

        [FieldOffset(12)]
        public int Width;

        [FieldOffset(16)]
        public int Height;
    }
}
