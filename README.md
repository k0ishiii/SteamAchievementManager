# Steam Achievement Manager

[![CI](https://github.com/k0ishiii/SteamAchievementManager/actions/workflows/ci.yml/badge.svg)](https://github.com/k0ishiii/SteamAchievementManager/actions/workflows/ci.yml)
[![.NET 8.0](https://img.shields.io/badge/.NET-8.0--windows-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Version](https://img.shields.io/badge/version-8.3.0-blue.svg)](CHANGELOG.md)
[![License: zlib](https://img.shields.io/badge/License-zlib-lightgrey.svg)](LICENSE.txt)

A tool for viewing and editing your own achievements and statistics for games you own on
Steam, entirely through Steam's own local API — no save-file editing, no memory patching.

This is a modified version of [Steam Achievement Manager](https://github.com/gibbed/SteamAchievementManager)
by Rick Gibbed. The upstream code (version 7.0) is a WinForms application on .NET Framework
4.8; this version rebuilds it on .NET 8 and WPF, with a redesigned, testable architecture
underneath. It is not made or endorsed by the original author, nor by Valve. See
[License and attribution](#license-and-attribution).

---

## Overview & Architecture

SAM talks to a Steam client already running on the same machine over Steam's local IPC pipe
(`steamclient.dll`), the same interface Steam itself uses to expose achievement and
statistic data to games. Because that pipe is a 32-bit native module, the whole solution —
every project, every published binary — targets **x86**, even on a 64-bit system; there is
no way around this without Steam changing its own ABI.

The application is split into two shells sharing one core:

- **SAM.Picker** lists the games you own and launches **SAM.Game** for whichever one you
  select, passing its App ID on the command line.
- **SAM.Game** connects to Steam for that one App ID and lets you view, unlock, lock, or
  invert individual achievements, and read or edit integer/float statistics.

Both shells are built on the same MVVM foundation: view models in `SAM.Core` hold no
reference to WPF at all, native interop is isolated in `SAM.API` behind interfaces the view
models actually depend on, and the WPF-specific pieces (theme, custom controls, image
decoding) live in `SAM.UI`, shared by both shells. See
[Project Structure](#project-structure) below for the full breakdown.

## Compared with upstream

| | Upstream SAM 7.0 (gibbed, WinForms) | SAM 8.3.0 (this project) |
| --- | --- | --- |
| **Framework** | .NET Framework 4.8, WinForms | .NET 8, WPF, C# 12 |
| **UI** | Standard light-themed WinForms controls | Dark-themed WPF UI, virtualized card/row lists, keyboard shortcuts and access keys, screen-reader labels |
| **Performance** | Every list item's full-size art loaded and held; UI controls rebuilt on every keystroke while searching | Virtualized wrap panel with an overscan buffer, an LRU byte-budgeted image cache, off-UI-thread image decoding, a single `Reset` per search/filter pass |
| **Thread Safety** | Native calls could end up running on the GC finalizer thread | Strict UI-thread affinity for native calls, with an off-thread decode path that hands back to the UI thread deliberately |
| **Reliability** | One subscriber throwing could break the callback loop for the rest of the session; a Steam disconnect failed silently | Per-subscriber fault isolation in the callback pump, automatic disconnect detection that gates every command that writes to Steam, and transient-vs-permanent classification for network failures so a blip doesn't lock an asset out for good |
| **Writes** | A store was reported as saved as soon as Steam accepted the request locally | Writes are reported only once Steam's own confirmation arrives; a store Steam refuses is reported as refused, and its values are re-read rather than left on screen |

## Features

- **Full achievement management** — unlock, lock, or invert achievements individually or in
  bulk. Nothing reaches Steam until you store, and resetting every statistic asks three times
  before it does anything.
- **Confirmed writes** — SAM waits for Steam's own answer before telling you something was
  saved, for an ordinary store and for every achievement of a gradual one. While a store is
  outstanding the status bar reads *Saving…*; if Steam refuses it — which it does when a value
  breaks a rule the game declared — you are told, your changes stay pending, and the values are
  re-read so the screen matches what Steam actually holds. A change you make while Steam is
  still answering is kept for the next store rather than taken as saved.
- **Statistic editing** — view and modify integer and float player statistics directly, with
  live validation against each statistic's declared range, increment-only rule and
  per-update change limit. Statistics that only a game server may write are shown but not
  offered for editing.
- **Instant search & filtering** — narrow a library of thousands of games, or a game's own
  achievement list, without a frame drop; the status bar reports the live match count.
- **High-performance virtualized scrolling** — a custom `VirtualizingWrapPanel` realizes only
  the rows near the viewport, with a small overscan buffer so fast scrolling doesn't churn
  containers.
- **Keyboard-first navigation** — window-wide shortcuts, access keys on tabs and buttons, and
  Up/Down arrow-key traversal of virtualized lists. See the [table below](#keyboard-shortcuts).
- **Non-blocking notification banners** — transient errors and confirmations surface as a
  dismissible banner with an optional Retry action, instead of a modal dialog that blocks
  everything else until it's clicked away. Confirmations close on their own after a few
  seconds; errors and warnings stay until you dismiss them.
- **Disconnection safety** — a persistent banner and automatic command gating the moment
  Steam's pipe goes away, so nothing is attempted against a dead connection.
- **Dark theme throughout**, including a custom-painted title bar and high-DPI-aware
  rendering.

## Keyboard Shortcuts

| Shortcut | Where | Action |
| --- | --- | --- |
| `Ctrl+F` | Picker & Achievement Manager (either tab) | Focus the search box |
| `Esc` | Picker & Achievement Manager | Clear the search box |
| `F5` | Picker & Achievement Manager | Refresh the game list / reload achievements & stats |
| `Ctrl+S` | Achievement Manager | Store pending changes |
| `Ctrl+Enter` | Picker | Launch the selected game |
| `Enter` | Picker (game list focused) | Launch the selected game |
| `↑` / `↓` | Achievement Manager | Move keyboard focus through the achievement or statistic list, one row at a time |
| `Alt+`&nbsp;*(underlined letter)* | Picker & Achievement Manager | Activate the matching tab or toolbar button |

## System Requirements

- **Operating system:** Windows 10 (1809+) or Windows 11.
- **Runtime:** [.NET Desktop Runtime 8.0 (x86)](https://dotnet.microsoft.com/download/dotnet/8.0).
  The **x86** build specifically — SAM talks to Steam's 32-bit `steamclient.dll` directly,
  so the x64 runtime cannot run it. Microsoft ended support for .NET 8 on 10 November 2026:
  install its last update (8.0.34 or later), and note that it receives no further security
  fixes. Moving SAM to .NET 10 is tracked as KI-8 in
  [docs/engineering/KNOWN_ISSUES.md](docs/engineering/KNOWN_ISSUES.md).
- **Steam:** installed, running, and logged into the account that owns the games you want
  to manage.

## Installation

1. Download the release archive, `SteamAchievementManager-<version>-win-x86.zip`, and its
   `.sha256` file from the repository's [Releases](https://github.com/k0ishiii/SteamAchievementManager/releases)
   page. The repository is private: the page opens only for accounts with access to it.
2. Extract **the whole archive**, keeping its files together in one folder, anywhere
   **outside** your Steam installation folder. SAM refuses to run from the Steam folder itself,
   so that it can never be mistaken for part of Steam.
3. Install the [.NET Desktop Runtime 8.0 (x86)](https://dotnet.microsoft.com/download/dotnet/8.0)
   if you do not already have it — the **x86** build, for the reason above. The archive is
   **not** self-contained: it carries the application, not a copy of .NET.
4. Start Steam and sign in.
5. Run **`SAM.Picker.exe`**.

> [!IMPORTANT]
> Keep `SAM.Picker.exe` and `SAM.Game.exe` together. The archive puts them in one folder, and
> each also recognises the older layout that gave each a folder of its own — but extracting
> only one of the two, or moving them apart afterwards, leaves the picker unable to open a game.
> Neither ever looks for the other anywhere else: not in the working directory, not on `PATH`.

Each release also ships a `.sha256` file beside the archive. To check a download:

```powershell
(Get-FileHash .\SteamAchievementManager-8.3.0-win-x86.zip -Algorithm SHA256).Hash
```

and compare the result with the first field of the `.sha256` file (or run `sha256sum -c` on it).

You can run SAM from any folder and from any working directory — a shortcut, a terminal
somewhere else, or a double-click from Explorer all behave the same.

There is no installer and nothing is written to the registry. Downloaded artwork and the
game list are cached under `%AppData%\SAM\Cache`, or beside the executable when that
location is not writable; deleting either is safe.

SAM has no account or service of its own and sends no telemetry. Apart from the local Steam
client, it contacts only `gib.me`, for the master game list the original author maintains,
and Steam's content servers, for game artwork and your avatar. When the game list cannot be
downloaded, the last cached copy is used.

## Usage

**Pick a game.** The picker downloads a master game list, checks which of those you own, and
shows the result. Type to filter — by name or by App ID — and press <kbd>Enter</kbd> or
double-click to open one. The type filters along the top control which categories are shown.
If a game is missing from the list entirely, enter its App ID in the *Add game* box: the view
narrows to that one game, and refreshing brings the full library back.

**Manage achievements.** Tick an achievement to unlock it, untick it to lock it again, or
use the bulk actions to change everything currently shown by the filter. Nothing reaches
Steam until you store: edits are staged locally first, each changed card is marked *PENDING*,
and the status bar keeps a count of what is pending. The search box filters achievements and
statistics alike, and shows on both tabs.

**Store your changes.** *Store changes* sends everything at once. *Store gradually* sends
achievements one at a time, waiting for Steam to confirm each before a short pause and the
next, so a large batch can be watched and stopped part-way through without losing what already
went through. Either way, SAM waits for Steam's confirmation before reporting anything as
saved.

**One window per game, and close the game first.** Opening a game that already has a window
brings that window forward. Steam shares a game's unsaved values, and its confirmations, between
every program connected to that game, so close the game itself while you change its
achievements: if it stored its own progress at that moment, SAM could not tell that
confirmation from its own.

**Edit statistics.** The Statistics tab lists integer and float statistics with their
current values. Editing them takes ticking *I understand that editing statistics can break
games* first. Values are validated as you type against the rules the game declared; a
statistic the game reserves for its own servers is shown but cannot be edited.

**Snapshots.** *Export snapshot* (under *More actions*) writes the achievements and statistics
currently on screen to a JSON or CSV file; a CSV is safe to open in a spreadsheet, since an ID
that looks like a formula is written as text. *Import snapshot* stages a previously exported
file for review — imported values are staged, never stored directly, a snapshot taken for a
different game is refused, and so is a file with any value that cannot be read exactly.
Statistics are imported only while statistic editing is turned on, and protected ones are
skipped, exactly as they are when edited by hand.

> [!NOTE]
> Achievements Steam marks as protected cannot be changed by any third-party tool, including
> this one. They are listed, but they will not accept an edit.

## Limitations

- Windows only, and only with the **x86** .NET 8 Desktop Runtime (see above), which Microsoft no
  longer supports.
- SAM works only through a running Steam client, on the games the signed-in account owns.
  When Steam goes away, every command that writes is disabled until SAM is reopened.
- Steam decides what may change. Protected achievements and statistics that only a game
  server may write cannot be changed; an increment-only statistic cannot go down, and every
  value must respect the limits the game declared. A store Steam refuses is reported as
  refused.
- One window per game, and the game itself should be closed while you edit it (see
  [Usage](#usage)).
- The picker needs the master game list from `gib.me`: on a first run without network
  access, there is no list to show.
- Open problems that are known but not yet fixed are listed in
  [docs/engineering/KNOWN_ISSUES.md](docs/engineering/KNOWN_ISSUES.md).

## Reporting problems

Report bugs and suggestions on the repository's
[issue tracker](https://github.com/k0ishiii/SteamAchievementManager/issues); the templates ask
for the SAM and Windows versions and the steps that lead to the problem. Report a security
problem privately instead, as [SECURITY.md](SECURITY.md) describes.

## Building & Testing

Building needs Windows and the .NET 8 SDK; the solution cannot be built on Linux or macOS,
because every project targets x86 (see above). Running the tests also needs the **x86** .NET 8
runtime: the test host loads both shells, so it is a 32-bit process too.

```powershell
git clone https://github.com/k0ishiii/SteamAchievementManager.git
cd SteamAchievementManager
dotnet restore SAM.sln
dotnet build SAM.sln -c Release -p:Platform=x86
dotnet test SAM.sln -c Release --no-build
```

Add `-t:Rebuild` to the build to rebuild every project from scratch. Debug and Release are
both expected to build with 0 warnings and 0 errors.

The tests never talk to Steam unless you ask them to. Everything that would reach the Steam
client is replaced by fakes, so running the suite cannot change anything on your account. The
few tests in the `SteamReal` category use the real client, on Valve's test app Spacewar, and run
only when the environment variable `SAM_STEAM_REAL` is `1`; see
[docs/engineering/TESTING.md](docs/engineering/TESTING.md).

To build a release package without publishing anything:

```powershell
./release.ps1 -PackageOnly
```

This builds and tests both configurations, publishes both shells for `win-x86`, and writes
`release-assets/SteamAchievementManager-<version>-win-x86.zip` with its `.sha256` checksum —
after checking that the archive holds exactly the expected files, that every binary is x86 and
stamped with the release version, that both shells ship identical shared assemblies, and that no
file names a folder of the machine that built it.
Without `-PackageOnly` it goes on, after an explicit confirmation, to commit, tag, push and
create the GitHub release.

## Project Structure

| Project | Purpose |
| --- | --- |
| **SAM.API** | The native interop layer: `ThisCall`-ABI wrappers around `steamclient.dll`'s vtables, the Steam callback pump, and native string marshaling. |
| **SAM.Core** | Platform-agnostic core: view models, the asset/disk cache, Steam service interfaces, and schema/KeyValue parsing. Deliberately has no reference to WPF or any other UI framework. |
| **SAM.UI** | The shared WPF layer: the dark theme, custom controls (`VirtualizingWrapPanel`, `ToolbarPanel`, `CachedImage`, `NotificationBanner`), value converters, and the in-memory image cache. |
| **SAM.Picker** | The game-picker shell — lists owned games and launches `SAM.Game` for the one you choose. Application entry point. |
| **SAM.Game** | The achievement & statistics manager shell for a single game. Application entry point. |
| **SAM.Tests** | The xUnit test suite, covering the view models, caching, parsing, the interop layer's contracts, the launchers, and the WPF controls and bindings. |

Engineering notes (architecture, Steam integration, testing, the release process and the
project's status) are in [docs/engineering](docs/engineering).

## Security

See [SECURITY.md](SECURITY.md) for supported versions and how to report a vulnerability
privately.

## License and attribution

Licensed under the [zlib License](LICENSE.txt), the licence of the original project.

- Steam Achievement Manager was written by Rick Gibbed; the original code is at
  [gibbed/SteamAchievementManager](https://github.com/gibbed/SteamAchievementManager).
- This is an altered version, not the original software: the code has been largely rewritten
  and extended since it was forked. [CHANGELOG.md](CHANGELOG.md) and the Git history record
  the changes.
- Steam is a trademark of Valve Corporation. This project is not affiliated with Valve.
