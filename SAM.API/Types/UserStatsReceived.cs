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
    /// <c>UserStatsReceived_t</c>, laid out exactly as Steam lays it out on Windows.
    /// </summary>
    /// <remarks>
    /// Steam declares its callback structures under <c>#pragma pack(push, 8)</c> on Windows, so
    /// the 64-bit steam id that follows the 32-bit result is aligned to 8: it sits at offset
    /// 16, not 12, and the whole structure is 24 bytes. The <c>Pack = 1</c> declaration this
    /// replaces read the first two fields correctly -- which is all the application uses -- but
    /// put <see cref="SteamIdUser"/> four bytes early, where it picked up the padding and only
    /// half of the real id.
    /// </remarks>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct UserStatsReceived
    {
        [FieldOffset(0)]
        public ulong GameId;

        [FieldOffset(8)]
        public int Result;

        [FieldOffset(16)]
        public ulong SteamIdUser;
    }
}
