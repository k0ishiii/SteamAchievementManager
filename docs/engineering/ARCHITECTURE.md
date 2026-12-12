# Architecture

## Projects and dependencies
```
SAM.API  <-  SAM.Core  <-  SAM.UI  <-  SAM.Picker, SAM.Game        SAM.Tests -> all five
```
| Project | Responsibility | Must not |
|---|---|---|
| `SAM.API` | `steamclient.dll` loading, vtable wrappers (`Wrappers/`, `Interfaces/`), callback pump (`Client`) | contain policy |
| `SAM.Core` | view models (`ViewModels/`), Steam services behind `ISteamStatsService` / `ISteamLibraryService`, schema and key-values parsing, disk/asset cache, the list of hidden games (`Settings/`), HTTP downloads, snapshots, companion-executable resolution | reference WPF |
| `SAM.UI` | dark theme (`Theme/Palette.xaml`, `Controls.xaml`, `Icons.xaml`), `ThemedWindow` (dark frame, fit to the work area), controls (`VirtualizingWrapPanel`, `ToolbarPanel`, `CachedImage`, `NotificationBanner`, `ActiveAccountBadge`), image decoding cache, crash guard | hold app state |
| `SAM.Picker` | game list window; launches `SAM.Game.exe <appId>` | talk to stats |
| `SAM.Game` | one game's achievements and statistics, one window per game (`GameInstanceGuard`); started with no argument it hands over to the picker | outlive its pipe |

Both shells are framework-dependent x86 executables, precompiled with ReadyToRun and published into one flat
folder.

## Runtime model
- **Thread affinity.** Every Steam call happens on the UI thread that opened the pipe. Long work yields the
  dispatcher (the picker's ownership scan yields at `Background` priority) instead of moving Steam calls to the
  thread pool. Off-thread work: file I/O, downloads, image decoding, schema parsing.
- **Callbacks.** A `DispatcherTimer` (100 ms, `Input` priority) calls `RunCallbacks`; subscriber exceptions are
  isolated and reported through `CrashGuard`.
- **Picker start.** The games the last complete check found for the signed-in account (`OwnedGameCache`) are
  confirmed again with Steam and listed first, while the game list is read off-thread; the whole list is then
  checked for games bought since. The account's list is saved only after a check that ran to the end while Steam
  was connected. Hidden games are left out of the view, not out of the check.
- **Store pipeline.** Edits are staged in view models and sent only by Store; acceptance happens on Steam's
  verdict, and each changed achievement shows where its change stands (`AchievementChangeState`). See
  `STEAM_INTEGRATION.md`.
- **Disposal.** Services refuse outbound calls once disposed; `App.OnExit` disposes the service, then the client.

## Data and files
- Schemas: `<Steam>\appcache\stats\UserGameStatsSchema_<appId>.bin` (binary key-values, bounded reader).
- Account: SteamID64, persona name and avatar come live from the running client (`SteamUser012`,
  `SteamFriends017`, `SteamUtils005`); no Steam file is read for them, nothing is downloaded, and the avatar is
  held in memory only (`STEAM_INTEGRATION.md`, "Account identity").
- Cache: `%AppData%\SAM\Cache\<category>\<shard>\<sha256>.bin` (fallback beside the executable), atomic writes,
  90-day prune; categories `logos`, `achievements`, `lists`. `lists` holds the game list and, per account, the App
  IDs and types of the games Steam confirmed it owns (`OwnedGameCache`: a line-based text format read strictly,
  keyed by a hash of the SteamID64; a file that does not parse is ignored and replaced after the next full check).
- Settings: `%AppData%\SAM\Settings\hidden-games.json` (fallback beside the executable),
  `{"version":1,"hiddenAppIds":[...]}`, at most 1 MB and 100,000 ids, written atomically (`HiddenGameList`). A
  file that does not parse is moved aside to `hidden-games.json.unreadable` (or `-2`, `-3`, ...) before the next
  save, never written over; one that cannot be opened is left alone, and read again and merged before the next
  save, which is refused while it still cannot be opened.
- Network: one shared `HttpClient`; 32 MB cap and an idle timeout per download; game list from `gib.me/sam`, read
  in one forward pass with DTDs refused (`GameCatalog`).
- Snapshots: JSON or CSV, written on request; imports are staged, never stored directly.

## Code conventions
- C# 12 on .NET 10, x86 only (`Directory.Build.props`); `.editorconfig` holds the formatting rules.
- Members are qualified with `this.`; booleans are compared explicitly (`== true`, `== false`); private fields
  are `_PascalCase`.
- Production `.cs` files carry the zlib licence header (`LICENSE.txt`); test files do not.
- Non-ASCII characters in C# source are written as Unicode escape sequences, never as literal characters.
- XML, XAML and MSBuild comments never contain two hyphens in a row: MSBuild and `release.ps1` cannot parse them.
- Changes go through a branch and a pull request. CI must pass on the pull request's last commit, and `master`
  moves to that commit by fast-forward, never by force-push. Commit subjects are short and typed (`fix: ...`,
  `feat: ...`, `docs: ...`).

## UI conventions
- Colours, sizes and styles come only from `SAM.UI/Theme`; text colours keep 4.5:1 contrast on every background.
- States must be visible without colour alone (labels such as NOT STORED, STORING…, STORE FAILED,
  UNCONFIRMED, PROTECTED, HIDDEN).
- Confirmations close themselves; errors and warnings stay until dismissed. No modal dialog for a transient result.
- Every interactive element has an accessible name (`AccessibleNameTests`); documented shortcuts must exist
  (`KeyboardShortcutTests`).
- Toolbars use `ToolbarPanel`: one line while it fits, whole groups wrapped to further lines below that; nothing
  is cut off at any width a window allows (`ToolbarLayoutTests`).
- Both shells derive from `ThemedWindow` and open centred at a set size; one that does not fit the work area of
  its monitor is shrunk to it, never below its minimum size (`WindowPlacementTests`, DECISIONS 18).
