<p align="center">
  <img src="docs/assets/icon.png" width="96" height="96" alt="">
</p>

<h1 align="center">Steam Achievement Manager</h1>

<p align="center">
  A minimal Windows app for managing Steam achievements and statistics.
</p>

<p align="center">
  <a href="https://github.com/k0ishiii/SteamAchievementManager/releases/latest"><b>Download</b></a>
  &nbsp;&middot;&nbsp;
  <a href="CHANGELOG.md">Changelog</a>
  &nbsp;&middot;&nbsp;
  <a href="SECURITY.md">Security</a>
</p>

<p align="center">
  <img src="docs/assets/screenshot.png" alt="SAM 9.0.0 showing the achievements of Spacewar, Valve's test app">
</p>

An altered version of [Steam Achievement Manager](https://github.com/gibbed/SteamAchievementManager) by Rick
Gibbed, rebuilt on .NET 10 and WPF. It is not made or endorsed by the original author, nor by Valve.

## Features

- **Your games.** Search by name or App ID, filter by type, or add a missing game by its App ID. Hide the games
  you do not want to see (right-click, or <kbd>Delete</kbd>) and bring them back from *Hidden games*; hiding
  changes nothing in Steam.
- **Achievements.** Unlock, lock or invert them one at a time, or everything the filter shows. Nothing reaches
  Steam until you store.
- **Statistics**, checked as you type against the rules the game declared. Editing them stays off until you turn
  it on.
- **Only what Steam confirms.** A change shows as stored once Steam has confirmed it; until then its card says
  *NOT STORED*, *STORING…*, *STORE FAILED* or *UNCONFIRMED*. *Store gradually* sends achievements one at a time
  and can be stopped part-way.
- **Snapshots** in JSON or CSV. An imported snapshot is staged for review, never stored directly.
- **Keyboard first.** <kbd>Ctrl</kbd>+<kbd>F</kbd> searches, <kbd>F5</kbd> refreshes, <kbd>Enter</kbd> opens a
  game, <kbd>Ctrl</kbd>+<kbd>S</kbd> stores, and <kbd>Alt</kbd> with an underlined letter picks a tab or button.

SAM works only through the Steam client running on your computer: no save file is edited and no game is patched.
Close a game before changing it in SAM, because Steam shares a game's unsaved values with every program connected
to it. Steam decides what may change, and SAM says when it refuses. If Steam closes or another account signs in,
SAM stops writing until it is started again.

## Download

1. Download `SteamAchievementManager-9.1.0-win-x86.zip` and its `.sha256` file from the
   [latest release](https://github.com/k0ishiii/SteamAchievementManager/releases/latest).
2. Extract the whole archive into a folder of its own, outside the Steam folder; SAM refuses to run from Steam's
   folder. Keep `SAM.Picker.exe` and `SAM.Game.exe` together.
3. Install the .NET 10 Desktop Runtime (x86) if you do not have it yet.
4. Start Steam, sign in, and run `SAM.Picker.exe`.

To check the download, compare the output of this command with the first field of the `.sha256` file:

```powershell
(Get-FileHash .\SteamAchievementManager-9.1.0-win-x86.zip -Algorithm SHA256).Hash
```

There is no installer and nothing goes into the registry. The game list, game artwork and, for each account,
the list of games Steam confirmed it owns are cached in `%AppData%\SAM\Cache`; the games you hide are listed in
`%AppData%\SAM\Settings`. SAM uses the folder beside the program when these cannot be written. Deleting the
cache is safe; deleting `Settings` shows every hidden game again. SAM sends no telemetry. Apart from the local
Steam client it contacts only `gib.me`, for the game list the original author maintains, and Steam's content
servers, for artwork. [docs/SECURITY-TESTING.md](docs/SECURITY-TESTING.md) shows how to check SAM's safety
yourself.

Releases before 9.0.0 need .NET 8, which is out of support. They stay on the
[releases page](https://github.com/k0ishiii/SteamAchievementManager/releases), marked as legacy, for reference
only.

## Requirements

- **Windows 11 or Windows 10.** Microsoft supports .NET 10 on Windows 10 only in its LTSC and Enterprise
  editions.
- **The [.NET 10 Desktop Runtime, x86](https://dotnet.microsoft.com/download/dotnet/10.0)**, even on 64-bit
  Windows: Steam's `steamclient.dll`, which SAM loads, is 32-bit. .NET 10 is supported until November 2028.
- **Steam**, running and signed in to the account whose games you want to change.

## Build and test

[![CI](https://github.com/k0ishiii/SteamAchievementManager/actions/workflows/ci.yml/badge.svg)](https://github.com/k0ishiii/SteamAchievementManager/actions/workflows/ci.yml)

Building needs Windows and the .NET 10 SDK. The tests also need the x86 .NET 10 runtime, because the test host
loads both 32-bit shells.

```powershell
git clone https://github.com/k0ishiii/SteamAchievementManager.git
cd SteamAchievementManager
dotnet build SAM.sln -c Release -p:Platform=x86
dotnet test SAM.sln -c Release --no-build
```

The tests never reach Steam: everything that would is replaced by fakes. The few `SteamReal` tests use the real
client, on Valve's test app Spacewar, and run only when the environment variable `SAM_STEAM_REAL` is `1`.
`./release.ps1 -PackageOnly` builds, tests and packages a release into `release-assets/` without publishing
anything. Engineering notes are in [docs/engineering](docs/engineering).

Report a bug in the [issue tracker](https://github.com/k0ishiii/SteamAchievementManager/issues), with the SAM and
Windows versions and the steps that lead to it; known problems are in
[KNOWN_ISSUES.md](docs/engineering/KNOWN_ISSUES.md). Report a security problem privately instead, as
[SECURITY.md](SECURITY.md) describes.

## License

Licensed under the [zlib License](LICENSE.txt), the licence of the original project.

- Steam Achievement Manager was written by Rick Gibbed; the original code is at
  [gibbed/SteamAchievementManager](https://github.com/gibbed/SteamAchievementManager).
- This is an altered version, not the original software. [CHANGELOG.md](CHANGELOG.md) and the Git history
  record the changes.
- Steam is a trademark of Valve Corporation. This project is not affiliated with Valve.
