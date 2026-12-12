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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SAM.Core.Caching;
using SAM.Core.IO;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.Settings
{
    /// <summary>
    /// The games a user hid from the picker, by Steam app id. A display choice kept on this computer
    /// only: hiding a game changes nothing in Steam, in the account or in the game's achievements.
    /// </summary>
    /// <remarks>
    /// Stored as <c>hidden-games.json</c> in <see cref="SettingsLocation"/>, written whole to a temporary
    /// file and renamed into place, so a write cut short leaves the previous list. A stored list is
    /// never written over unread:
    /// <list type="bullet">
    /// <item>one that could not be opened (another program holding it, say) is read again before the
    /// next save, and what it held is kept along with the new choice; while it still cannot be read,
    /// nothing is written;</item>
    /// <item>one that is damaged is moved aside, to <c>hidden-games.json.unreadable</c>, before the
    /// first new list is written.</item>
    /// </list>
    /// Either way the list starts empty and says why through <see cref="LoadProblem"/>. Changes are
    /// made on the UI thread; saves run in the background, one at a time, each writing the list as it
    /// then is.
    /// </remarks>
    public sealed class HiddenGameList
    {
        internal const string FileName = "hidden-games.json";
        internal const string UnreadableSuffix = ".unreadable";
        internal const long MaximumFileLength = 1024 * 1024;
        internal const int MaximumCount = 100_000;
        internal const int CurrentVersion = 1;

        private readonly object _Lock = new();
        private readonly HashSet<uint> _AppIds = new();
        private readonly IReadOnlyList<string> _Folders;
        private readonly SemaphoreSlim _SaveGate = new(1, 1);

        /// <summary>A stored list that could not be read when this one was loaded, until a save deals with it.</summary>
        private string _UnreadPath;

        /// <summary>An empty list that is kept in memory only, never read or written.</summary>
        public HiddenGameList()
        {
        }

        private HiddenGameList(IReadOnlyList<string> folders, IEnumerable<uint> appIds, string unreadPath, string loadProblem)
        {
            this._Folders = folders;
            this._UnreadPath = unreadPath;
            this.LoadProblem = loadProblem;
            if (appIds != null)
            {
                this._AppIds.UnionWith(appIds);
            }
        }

        /// <summary>
        /// What to tell the user when the stored list could not be read, and what happens to it; or
        /// <see langword="null"/> when it could be read, or there was none.
        /// </summary>
        public string LoadProblem { get; }

        public int Count
        {
            get
            {
                lock (this._Lock)
                {
                    return this._AppIds.Count;
                }
            }
        }

        /// <summary>The hidden app ids, in ascending order.</summary>
        public IReadOnlyList<uint> AppIds
        {
            get
            {
                lock (this._Lock)
                {
                    return this._AppIds.OrderBy(id => id).ToArray();
                }
            }
        }

        /// <summary>Reads the list from the user's settings folder.</summary>
        public static HiddenGameList Load() => LoadFrom(SettingsLocation.Candidates);

        /// <summary>
        /// Reads the list from the first of <paramref name="folders"/> that holds one; saves go to the
        /// first of them that can be written.
        /// </summary>
        internal static HiddenGameList LoadFrom(IReadOnlyList<string> folders)
        {
            if (folders == null)
            {
                throw new ArgumentNullException(nameof(folders));
            }

            foreach (var folder in folders)
            {
                if (string.IsNullOrEmpty(folder) == true)
                {
                    continue;
                }

                var path = Path.Combine(folder, FileName);
                if (File.Exists(path) == false)
                {
                    continue;
                }

                var appIds = TryRead(path, out var problem, out var couldNotOpen);
                return appIds != null
                    ? new(folders, appIds, null, null)
                    : new(folders, null, path, DescribeLoadProblem(problem, couldNotOpen));
            }

            return new(folders, null, null, null);
        }

        public bool Contains(uint appId)
        {
            lock (this._Lock)
            {
                return this._AppIds.Contains(appId);
            }
        }

        /// <summary>Hides <paramref name="appId"/>. False, and nothing changes, for 0 or a game already hidden.</summary>
        public bool Hide(uint appId)
        {
            lock (this._Lock)
            {
                return appId != 0 && this._AppIds.Count < MaximumCount && this._AppIds.Add(appId) == true;
            }
        }

        /// <summary>Shows <paramref name="appId"/> again. False, and nothing changes, when it was not hidden.</summary>
        public bool Restore(uint appId)
        {
            lock (this._Lock)
            {
                return this._AppIds.Remove(appId);
            }
        }

        /// <summary>Shows every hidden game again; returns how many there were.</summary>
        public int RestoreAll()
        {
            lock (this._Lock)
            {
                var restored = this._AppIds.Count;
                this._AppIds.Clear();
                return restored;
            }
        }

        /// <summary>
        /// Writes the list as it is now. True once it is on disk, or at once for a list kept in memory;
        /// false when nothing could be written, or when a stored list that could not be opened still
        /// cannot be, which is never written over.
        /// </summary>
        public async Task<bool> SaveAsync(CancellationToken cancellationToken)
        {
            if (this._Folders == null)
            {
                return true;
            }

            await this._SaveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this._UnreadPath != null && this.SettleUnreadList() == false)
                {
                    return false;
                }

                var folder = CacheLocation.Resolve(this._Folders);
                if (folder == null)
                {
                    return false;
                }

                return await AsyncFile
                    .TryWriteAllBytesAtomicAsync(Path.Combine(folder, FileName), Serialize(this.AppIds), cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                this._SaveGate.Release();
            }
        }

        internal static byte[] Serialize(IEnumerable<uint> appIds)
        {
            using MemoryStream stream = new();
            using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", CurrentVersion);
                writer.WriteStartArray("hiddenAppIds");
                foreach (var appId in appIds)
                {
                    writer.WriteNumberValue(appId);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return stream.ToArray();
        }

        /// <summary>
        /// The ids in <paramref name="data"/>, or <see langword="null"/> with the reason when it is not a list
        /// this version wrote: an object with <c>version</c> 1 and a <c>hiddenAppIds</c> array of app ids.
        /// A repeated id is kept once.
        /// </summary>
        internal static HashSet<uint> TryParse(byte[] data, out string problem)
        {
            problem = null;
            if (data == null || data.Length == 0)
            {
                problem = "the file is empty";
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 8 });
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    root.TryGetProperty("version", out var version) == false ||
                    version.ValueKind != JsonValueKind.Number ||
                    version.TryGetInt32(out var number) == false ||
                    number != CurrentVersion)
                {
                    problem = "it is not a list of hidden games this version of SAM can read";
                    return null;
                }

                if (root.TryGetProperty("hiddenAppIds", out var list) == false || list.ValueKind != JsonValueKind.Array)
                {
                    problem = "it does not say which games are hidden";
                    return null;
                }

                HashSet<uint> appIds = new();
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Number || item.TryGetUInt32(out var appId) == false || appId == 0)
                    {
                        problem = "it holds something that is not a Steam app id";
                        return null;
                    }

                    if (appIds.Add(appId) == true && appIds.Count > MaximumCount)
                    {
                        problem = "it holds more games than SAM keeps hidden";
                        return null;
                    }
                }

                return appIds;
            }
            catch (JsonException)
            {
                problem = "it is damaged";
                return null;
            }
        }

        private static string DescribeLoadProblem(string problem, bool couldNotOpen) => couldNotOpen == true
            ? "Your list of hidden games could not be opened, so every game is shown for now. It is read " +
              "again, and kept, before anything is saved."
            : "Your list of hidden games could not be read (" + problem + "), so every game is shown. When " +
              "you next hide a game, the old file is kept as " + FileName + UnreadableSuffix + ".";

        /// <summary>
        /// Deals with a stored list that could not be read at load, before anything is written over it.
        /// Returns false when it still cannot be opened, so the save must not go ahead.
        /// </summary>
        private bool SettleUnreadList()
        {
            var path = this._UnreadPath;
            var recovered = TryRead(path, out var problem, out var couldNotOpen);
            if (recovered != null)
            {
                // Readable now (it was only held open for a moment): what it held is kept, with
                // whatever was hidden since.
                lock (this._Lock)
                {
                    foreach (var appId in recovered)
                    {
                        if (this._AppIds.Count >= MaximumCount)
                        {
                            break;
                        }

                        this._AppIds.Add(appId);
                    }
                }
            }
            else if (couldNotOpen == true)
            {
                return false;
            }
            else
            {
                SetAside(path);
            }

            this._UnreadPath = null;
            return true;
        }

        private static HashSet<uint> TryRead(string path, out string problem, out bool couldNotOpen)
        {
            couldNotOpen = false;
            byte[] data;
            try
            {
                using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > MaximumFileLength)
                {
                    problem = "it is far too large";
                    return null;
                }

                data = new byte[stream.Length];
                stream.ReadExactly(data);
            }
            catch (FileNotFoundException)
            {
                // Gone since: there is nothing left to protect.
                problem = null;
                return new();
            }
            catch (DirectoryNotFoundException)
            {
                problem = null;
                return new();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                couldNotOpen = true;
                problem = "it could not be opened";
                return null;
            }

            return TryParse(data, out problem);
        }

        /// <summary>
        /// Keeps a damaged list as <c>hidden-games.json.unreadable</c> rather than writing over it, without
        /// replacing one an earlier damaged list left there.
        /// </summary>
        private static void SetAside(string path)
        {
            var aside = path + UnreadableSuffix;
            for (var copy = 2; File.Exists(aside) == true && copy <= 100; copy++)
            {
                aside = _($"{path}{UnreadableSuffix}-{copy}");
            }

            try
            {
                File.Move(path, aside, overwrite: true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Could not be moved: written over all the same, since it could not be read and the
                // user's new choice should not be lost with it.
            }
        }
    }
}
