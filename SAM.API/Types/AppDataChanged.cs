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
    /// <c>AppDataChanged_t</c>: Steam has new metadata -- a name, artwork -- for an app.
    /// </summary>
    /// <remarks>
    /// Only the app id at its start is read. What follows it in Steam's declaration is a pair of
    /// one-byte flags about where the change came from, which this used to declare as a single
    /// <see cref="bool"/> -- marshalled as a four-byte BOOL, so both flags and two bytes of
    /// padding -- and the library dropped every notification for which that came out zero.
    /// Nothing here needs to know where a change came from.
    /// </remarks>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct AppDataChanged
    {
        public uint Id;
    }
}
