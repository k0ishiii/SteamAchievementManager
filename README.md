# Steam Achievement Manager

[![CI](https://github.com/k0ishiii/SteamAchievementManager/actions/workflows/ci.yml/badge.svg)](https://github.com/k0ishiii/SteamAchievementManager/actions/workflows/ci.yml)

Steam Achievement Manager (SAM) shows and changes the achievements and statistics of the games your
Steam account owns. It works only through the Steam client running on your computer, with Steam's own
interface for achievements and statistics: no save file is edited and no game is patched.

This is a modified version of [Steam Achievement Manager](https://github.com/gibbed/SteamAchievementManager)
by Rick Gibbed, rebuilt on .NET 10 and WPF. It is not made or endorsed by the original author, nor by Valve.

## What it does

- **Lists your games.** The picker shows the games the signed-in account owns. Search by name or App ID,
  filter by type, or add a missing game by its App ID. Both windows show the account's name and avatar as
  the Steam client reports them.
- **Changes achievements.** Unlock, lock or invert them one at a time, or everything the filter shows.
  Nothing reaches Steam until you store.
- **Edits statistics.** Integer and float statistics, checked as you type against the rules the game
  declared. Editing them stays off until you turn it on.
- **Reports only what Steam confirmed.** A change counts as saved once Steam has answered for it.
  *Store gradually* sends achievements one at a time and can be stopped part-way.
- **Keeps snapshots.** Export what is on screen to JSON or CSV. An imported snapshot is staged for
  review, never stored directly.
- **Works from the keyboard**, in a dark theme.

## Requirements

- **Windows 11 or Windows 10.** Microsoft supports .NET 10 on Windows 10 only in its LTSC and Enterprise
  editions.
- **The [.NET 10 Desktop Runtime, x86](https://dotnet.microsoft.com/download/dotnet/10.0)**, even on 64-bit
  Windows: Steam's `steamclient.dll`, which SAM loads, is 32-bit. .NET 10 is supported until November 2028.
  SAM 8.3.0 and earlier need .NET 8 instead, which went out of support on 10 November 2026.
- **Steam**, running and signed in to the account whose games you want to change.

## Install

1. From [Releases](https://github.com/k0ishiii/SteamAchievementManager/releases), download
   `SteamAchievementManager-8.3.0-win-x86.zip` and its `.sha256` file. The repository is private: the page
   opens only for accounts with access to it.
2. Extract the whole archive into a folder of its own, outside the Steam folder; SAM refuses to run from
   Steam's folder. Keep `SAM.Picker.exe` and `SAM.Game.exe` together.
3. Install the .NET 10 Desktop Runtime (x86) if you do not have it yet.
4. Start Steam, sign in, and run `SAM.Picker.exe`.

To check the download, compare the output of this command with the first field of the `.sha256` file:

```powershell
(Get-FileHash .\SteamAchievementManager-8.3.0-win-x86.zip -Algorithm SHA256).Hash
```

There is no installer and nothing goes into the registry. The game list and game artwork are cached in
`%AppData%\SAM\Cache`, or beside the program when that folder cannot be written; deleting the cache is safe.
SAM sends no telemetry. Apart from the local Steam client it contacts only `gib.me`, for the game list the
original author maintains, and Steam's content servers, for artwork.

## Using SAM

- **Open a game** with <kbd>Enter</kbd> or a double-click. Each game gets one window; opening it again
  brings that window forward.
- **Close the game itself first.** Steam shares a game's unsaved values, and its confirmations, between
  every program connected to that game, so a store by the game could be taken for SAM's own.
- **Tick or untick achievements.** Changed ones are marked *PENDING* until you choose *Store changes* or
  *Store gradually*.
- **Statistics** can be edited after ticking *I understand that editing statistics can break games*.
- **Snapshots** are under *More actions*. A snapshot of another game, or one holding a value that cannot be
  read exactly, is refused.

Steam decides what may change. Protected achievements, statistics that only a game server may write, and
decreases of increment-only statistics are refused, and SAM tells you so.

## Keyboard shortcuts

| Shortcut | Where | Action |
| --- | --- | --- |
| `Ctrl+F`, `Esc` | Both windows | Focus the search box, clear it |
| `F5` | Both windows | Refresh the game list, or reload achievements and statistics |
| `Enter`, `Ctrl+Enter` | Picker | Open the selected game |
| `Ctrl+S` | Game window | Store pending changes |
| `↑`, `↓` | Game window | Move through the achievement or statistic list |
| `Alt` + underlined letter | Both windows | Activate that tab or toolbar button |

## Limitations

- Windows only, x86 only, and only through a running Steam client, for games the signed-in account owns.
  If Steam closes or another account signs in, the windows stop writing until SAM is started again.
- The first start needs the game list from `gib.me`; later, the cached copy is used when it cannot be
  downloaded.
- Known open problems are listed in [docs/engineering/KNOWN_ISSUES.md](docs/engineering/KNOWN_ISSUES.md).

## Build and test

Building needs Windows and the .NET 10 SDK. The tests also need the x86 .NET 10 runtime, because the test
host loads both 32-bit shells.

```powershell
git clone https://github.com/k0ishiii/SteamAchievementManager.git
cd SteamAchievementManager
dotnet build SAM.sln -c Release -p:Platform=x86
dotnet test SAM.sln -c Release --no-build
```

The tests never reach Steam: everything that would is replaced by fakes. The few `SteamReal` tests use the
real client, on Valve's test app Spacewar, and run only when the environment variable `SAM_STEAM_REAL` is
`1`. `./release.ps1 -PackageOnly` builds, tests and packages a release into `release-assets/` without
publishing anything. Engineering notes are in [docs/engineering](docs/engineering).

## Reporting problems

Use the [issue tracker](https://github.com/k0ishiii/SteamAchievementManager/issues), with the SAM and
Windows versions and the steps that lead to the problem. Report a security problem privately instead, as
[SECURITY.md](SECURITY.md) describes.

## License and attribution

Licensed under the [zlib License](LICENSE.txt), the licence of the original project.

- Steam Achievement Manager was written by Rick Gibbed; the original code is at
  [gibbed/SteamAchievementManager](https://github.com/gibbed/SteamAchievementManager).
- This is an altered version, not the original software. [CHANGELOG.md](CHANGELOG.md) and the Git history
  record the changes.
- Steam is a trademark of Valve Corporation. This project is not affiliated with Valve.
