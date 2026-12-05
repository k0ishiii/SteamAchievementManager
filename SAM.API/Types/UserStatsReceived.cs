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
    /// Steam declares its callback structures under <c>#pragma pack(push, 8)</c> on Windows, but
    /// the steam id is a <c>CSteamID</c>, and <c>steamclientpublic.h</c> declares that class under
    /// <c>#pragma pack(push, 1)</c>: its alignment is 1, so it follows the 32-bit result directly,
    /// at offset 12. The structure is still 24 bytes, because its leading 64-bit game id gives the
    /// whole of it an alignment of 8 and that pads its tail. (8.2.0 moved the id to offset 16 on
    /// the reasoning that a 64-bit member is 8-aligned; that is true of a plain uint64, not of a
    /// class Steam packs to 1, and Proton's generated Windows layout of this structure agrees:
    /// <c>m_steamIDUser</c> at 12, then 4 bytes of padding. Nothing reads the id today, so the
    /// mistake never showed.)
    /// </remarks>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct UserStatsReceived
    {
        [FieldOffset(0)]
        public ulong GameId;

        [FieldOffset(8)]
        public int Result;

        [FieldOffset(12)]
        public ulong SteamIdUser;
    }
}
