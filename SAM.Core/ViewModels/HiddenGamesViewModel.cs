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
using System.Collections.ObjectModel;
using System.Globalization;
using static SAM.Core.InvariantShorthand;

namespace SAM.Core.ViewModels
{
    /// <summary>One game hidden from the picker, as the Hidden games dialog lists it.</summary>
    public sealed class HiddenGameItem
    {
        public HiddenGameItem(uint appId, string name)
        {
            this.AppId = appId;
            this.Name = string.IsNullOrWhiteSpace(name) == true ? _($"App {appId}") : name.Trim();
        }

        public uint AppId { get; }

        public string Name { get; }

        public string IdText => this.AppId.ToString(CultureInfo.InvariantCulture);

        /// <summary>For the Restore button's accessible name, which has to say which game it restores.</summary>
        public string RestoreName => "Unhide " + this.Name;
    }

    /// <summary>
    /// The Hidden games dialog: every game hidden from the picker, each with a way to show it again.
    /// Each change takes effect in the picker at once.
    /// </summary>
    public sealed class HiddenGamesViewModel : ObservableObject
    {
        private readonly GameLibraryViewModel _Library;

        public HiddenGamesViewModel(GameLibraryViewModel library)
        {
            this._Library = library ?? throw new ArgumentNullException(nameof(library));
            this.Games = new(library.GetHiddenGames());
            this.RestoreCommand = new(
                parameter => this.Restore(parameter as HiddenGameItem),
                parameter => parameter is HiddenGameItem);
            this.RestoreAllCommand = new(this.RestoreAll, () => this.Games.Count > 0);
        }

        public ObservableCollection<HiddenGameItem> Games { get; }

        public RelayCommand RestoreCommand { get; }

        public RelayCommand RestoreAllCommand { get; }

        /// <summary>
        /// Asked, with the number of games, before every hidden game is shown again; false keeps them
        /// hidden. Unset, nothing is asked.
        /// </summary>
        public Func<int, bool> ConfirmRestoreAll { get; set; }

        public bool IsEmpty => this.Games.Count == 0;

        public string Summary => this.Games.Count switch
        {
            0 => "To hide a game, right-click it in the Picker, or select it and press Delete.",
            1 => "1 game is hidden from the Picker. Hiding a game changes nothing in Steam.",
            _ => _($"{this.Games.Count:N0} games are hidden from the Picker. Hiding a game changes nothing in Steam."),
        };

        private void Restore(HiddenGameItem item)
        {
            if (item == null)
            {
                return;
            }

            this._Library.RestoreGame(item.AppId);
            this.Games.Remove(item);
            this.RaiseCountChanged();
        }

        private void RestoreAll()
        {
            if (this.Games.Count == 0 ||
                (this.ConfirmRestoreAll != null && this.ConfirmRestoreAll(this.Games.Count) == false))
            {
                return;
            }

            this._Library.RestoreAllGames();
            this.Games.Clear();
            this.RaiseCountChanged();
        }

        private void RaiseCountChanged()
        {
            this.Raise(nameof(this.IsEmpty), nameof(this.Summary));
            this.RestoreAllCommand.RaiseCanExecuteChanged();
        }
    }
}
