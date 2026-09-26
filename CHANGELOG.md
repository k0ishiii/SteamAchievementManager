# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this
project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [8.2.0] - 2026-09-25

A reliability and security release, and the result of a second full audit of the codebase.
Every finding below was fixed and pinned with a regression test; the suite grew from 340 to
519 tests. Nothing about how you use SAM changes -- except that snapshot export and import can
be reached from their menu again.

### Fixed

- **"More actions" did nothing.** Opened with a click, the menu was never pointed at the button
  it belongs to, and the binding meant to do that could not resolve -- so *Export snapshot* and
  *Import snapshot* were bound to no command at all, and choosing either did nothing.
- **Statistic limits were misread on non-English systems.** Steam writes numbers with a period
  for the decimal separator. On a system set to Italian, German, French and many other
  languages, SAM read a float statistic's "0.5" as 5 and "100.5" as 1005, so edits were checked
  against the wrong limits: valid values refused, invalid ones allowed.
- **Imported snapshots came up invalid on the same systems.** Every fractional statistic in an
  imported snapshot was staged as text the editor could not read, and showed *Not a number.*
- **A failed store could be committed later anyway.** Setting a value only changes Steam's local
  copy; a store commits everything set since the last one. When a store failed part-way
  through, what it had already set stayed staged inside Steam while SAM showed it as reverted,
  and the next store that succeeded -- of anything -- committed it too. SAM now puts Steam's
  values back when it abandons a store, for both the ordinary and the queued store.
- **"NaN" was accepted as a statistic value** and would have been sent to Steam, since it slips
  past every range check; so was an infinity when the game declared no limit. Both are now
  validation errors.
- **SAM could keep running with no window after a failed start.** An unexpected error while
  connecting to Steam -- a Steam client that does not provide an interface SAM needs, for
  example -- left the process running invisibly, still connected to Steam. It now explains what
  went wrong and exits, and an incompatible Steam is reported as that rather than as *Steam is
  not running*.
- **Damaged artwork in the cache was never replaced.** A truncated image in the local cache
  failed to decode on every request and was never discarded; it is now dropped and fetched again.
- **An achievement or statistic declared twice** in a game's schema was shown twice and made
  snapshot import fail without a word. The first declaration is used, as Steam itself does, and
  a Steam config file with a repeated key no longer fails to load at all.
- **Errors inside toolbar commands vanished.** A command that failed simply appeared to do
  nothing; the failure is now reported like any other unexpected error.
- **Enter in the "Add game" box ignored the rules the button follows.** It worked mid-refresh,
  clearing the library under the scan still filling it, and after Steam had disconnected. The box
  also no longer accepts 0, or an ID written with a regional number format.
- **The game list scan kept querying Steam after it had disconnected**, for every remaining
  game in the catalogue.
- **Exporting a snapshot failed outright** for a game holding a NaN or infinite float
  statistic.

### Security

- **The achievement manager started the picker by bare file name.** Run on its own, SAM.Game
  hands over to SAM.Picker, and it named its target the way 8.1.0 stopped the picker naming
  SAM.Game: in the per-shell-folder layout of the 8.0.0 and 8.1.0 archives, Windows then looked
  for it in the current working directory and on `PATH`. Both shells now resolve the other to
  a full path -- beside themselves, or in a sibling folder -- and nothing is searched for.
- **Downloads are bounded and can be abandoned.** A download is capped at 32 MB and checked as it
  arrives, instead of being buffered whole in a 32-bit process before its size was known, and it
  gives up when the server stops sending: a server that sent headers and then stalled used to
  hold the download open for the rest of the session.
- **Schema parsing is linear-time.** A malformed schema carrying one very long string made the
  binary reader take quadratic time -- a hang rather than an error for a maximum-size file -- and
  a truncated one could terminate a debug build outright.
- **CSV snapshots are safe to open in a spreadsheet.** Achievement and statistic IDs come from
  the game's schema; one shaped like a formula (`=`, `+`, `-`, `@`) is now written with a leading
  apostrophe, so a spreadsheet shows it as text instead of running it (CWE-1236). Snapshots
  still round-trip exactly.
- **Imports read exactly or not at all.** A snapshot row whose achievement state, statistic value
  or app ID cannot be read now refuses the whole file. It used to be read as `false` or `0` --
  which stages a lock or a reset -- and a JSON snapshot missing one of those values is refused
  the same way.
- **Steam's install path must be absolute.** A relative, empty or non-text registry value is
  treated as Steam not being installed, rather than being resolved against the working
  directory -- or, for a value that is not text, crashing startup.

### Packaging

- **The archive really is one folder.** The 8.1.0 changelog described a single-folder archive,
  but the package actually published kept `SAM.Picker\` and `SAM.Game\` apart and carried debug
  symbols. The 8.2.0 archive holds both executables and their shared assemblies in one folder,
  with the README, changelog, license and security policy beside them, and no symbols.
- **A checksum ships with the archive**, as a `.sha256` file in the format `sha256sum -c` reads,
  and the release notes carry it too. The v8.1.0 release notes showed a placeholder where the
  checksum belonged, and the checksum file committed beside the 8.1.0 archive does not match it.

### Internal / Engineering

- The release script no longer depends on the machine it was written on. It checks that every
  shipped binary is x86 and stamped with the release version, that both shells ship identical
  copies of their shared assemblies, and that the archive holds exactly the expected files; it
  can build and verify a package without publishing anything (`-PackageOnly`); and its scratch
  folder can no longer end up in a commit, as it did in the v8.1.0 release commit.
- Steam's library service now stops at disposal for calls going out, not only for callbacks
  coming back, matching the stats service since 8.0.0.
- The interop layer's delegate cache keys on a function's signature as well as its address, and
  `UserStatsReceived` reads the steam id from the offset Steam actually writes it to (the field
  was unused, so nothing visible changes).
- New test coverage includes a WPF binding-error check over both windows in every state -- which
  is what found the broken menu -- the interop layer's contracts, end-to-end schema loading, the
  launchers, the game catalogue parser, and the command infrastructure. Two focus tests that
  depended on the test window being in the foreground now check the focus the shortcut sets.

## [8.1.0] - 2026-09-09

A bug-fix release. The 8.0.0 archive shipped each shell in its own folder, and the picker
could not start the achievement manager from that layout at all -- every attempt failed with
*Failed to start SAM.Game.exe*. That is fixed, in the code and in the packaging, and the
interface picked up the round of polish that the fix made room for.

### Fixed

- **"Failed to start SAM.Game.exe".** The picker asked the operating system to find
  `SAM.Game.exe` by name. A bare file name is resolved against the running program's own
  folder, the current working directory and `PATH` -- and never against the working directory
  set for the process being started, which is what the code appeared to rely on. Every
  development build happens to put both shells in one folder, so it always worked while being
  built; the published archive gave each shell a folder of its own and there was nothing
  beside the picker to find. The picker now resolves the manager to a full path before
  starting it, and looks in both layouts, so an 8.0.0-style extraction works too.
- **The tab access keys work.** The Achievements and Statistics tabs advertised Alt+A and
  Alt+T, and the README documented them, but the tab template never asked its content
  presenter to recognise access keys -- so the underscore was drawn literally, as
  *_Achievements* and *Statis_tics*, and neither shortcut did anything at all.
- **Launch failures now say what went wrong.** A missing `SAM.Game.exe`, a blocked start and
  a start that failed for any other reason were all reported with the same message. Each now
  says which it was and what to do about it -- extract the whole archive, check the folder is
  not blocked, and so on -- rather than naming an executable and stopping there.

### Improved

- **Empty lists explain themselves.** A list showing nothing now says why. "This game has no
  achievements" and "nothing matched your search" are different situations with different
  answers, and the answer names the control that would fix it: the search box, the filter
  buttons, or the category toggles. The picker distinguishes a library that never arrived
  from one the filters are hiding, and counts how many games are actually behind a category
  that is turned off.
- **Loading is visible where the result will appear.** A list still being read from Steam
  shows that in the list area, instead of leaving a blank panel that reads as an empty one.
- **Statistic rows.** While an edit is staged, the row shows the value Steam actually holds
  beside the one being typed, so a pending change is visibly a change *from* something. The
  editor's tooltip now states the rules that statistic is checked against -- its range, its
  increment-only rule, its per-update limit, and whether only a game server may write it --
  and stays silent for a statistic the game placed no rules on.
- **Rows and cards respond to the pointer.** Achievement cards and statistic rows now
  highlight under the cursor, matching how every other surface in the application behaves.
- **Wording.** Progress messages use a consistent ellipsis, matching the rest of the
  interface.

### Packaging

- The release archive now puts both executables in **one folder**, which is the layout the
  documentation has always described and the one the picker is built around.

## [8.0.0] - 2026-09-08

The 8.0.0 release is the result of a full forensic audit of the codebase and four rounds of
targeted remediation. Most of the work is in how SAM talks to Steam: it no longer treats a
locally-accepted write as a saved one, it stops cleanly when the window closes, and it
refuses edits Steam's own schema says it cannot make. Nothing about how you use it has
changed.

### Added

- **Steam store confirmation.** Storing now waits for Steam's own verdict before reporting
  anything. The status bar shows *Saving…* while the request is outstanding, then either
  confirms it or reports that Steam refused it. When Steam rejects a store it also rolls the
  values back on its side, so SAM re-reads them instead of leaving the screen showing values
  Steam does not hold.
- **Statistic rules from the game's own schema.** The editor now honours a statistic's
  per-update change limit, and marks statistics that only a game server may write as
  read-only instead of offering an edit Steam is certain to refuse.
- **Account avatar.** The account badge shows the signed-in account's avatar, falling back
  to Steam's CDN when no local copy is cached and to a plain glyph when neither resolves.

### Improved

- **Interface polish throughout.** Refined spacing, hierarchy and state feedback across both
  shells: clearer separation between an achievement's title, description and state; more
  legible statistic rows; and calmer, more consistent toolbars and status bars.
- **Motion.** Hover, press, focus and selection changes now transition rather than snapping,
  at a duration chosen to read as responsive rather than animated.
- **Focus visibility.** Keyboard focus is now distinguishable from hover on every interactive
  surface, instead of sharing the same accent outline.
- **Accessibility.** Icon-only controls, list regions and status text carry proper
  screen-reader names, and the status line announces changes politely rather than
  interrupting.
- **Wording.** Error, validation and confirmation messages were reviewed for consistency and
  plain language; no message exposes internal or Steamworks terminology.
- **Queued store availability.** The command is now offered only when there are achievements
  to work through, instead of appearing available for a statistics-only edit it could not
  carry.

### Fixed

- **A queued store kept writing to Steam after its window closed.** Closing the manager now
  stops the run; an item already being written finishes, but no further one is started.
- **A background reload could unlock destructive actions mid-write.** When Steam redelivered
  stats during a queued store, the screen reported itself idle and re-enabled *Reset All
  Stats* while the queue was still writing.
- **Outbound Steam calls could reach a disposed service.** Every call into Steam now stops at
  disposal, not just the callbacks coming back.
- **Success was reported for stores Steam had refused.** See *Steam store confirmation* above.
- **A queued store with only statistic edits did nothing, silently.**
- **A late verdict from a queued run could be applied to a later store**, reporting that store
  as saved on the strength of an answer to a different request.
- **The progress indicator could stay on screen** after Steam disconnected mid-store.
- **Requesting stats before Steam was ready** raised an error instead of reporting that the
  request could not be made.
- Steam's install path is read once rather than on every access, and a native buffer is now
  released even if reading it fails.

### Security

- **Avatar paths are validated.** The avatar identifier read from Steam's `loginusers.vdf` is
  checked against its expected shape before it is used to build a file path. A malformed
  value — including one that walks out of the avatars folder or names an absolute path — is
  rejected rather than repaired.
- **Bounded reads.** The avatar read and the text-config loader both check a file's size
  before reading it, rather than after.

### Internal / Engineering

- The two deepest Steam interop calls were verified against a live Steam client rather than
  assumed correct; the native declarations were left unchanged as a result.
- Continuous integration installs the 32-bit runtime the test host needs, instead of relying
  on the build image happening to provide one.
- Version metadata now has one authoritative source; the release pipeline no longer rewrites
  it, and the HTTP user agent is derived from the build.
- The test suite grew from 155 to 309 tests, including regression coverage for every defect
  above and adversarial coverage for the path-validation work.

## [7.2.4] - 2026-08-29

### Fixed

- **Search Box Alignment**: Text boxes now explicitly force left/center content alignment;
  the search boxes' padding and their placeholder text's margin are aligned exactly, so
  neither the caret nor the placeholder drifts from where typed text actually starts.
- **Steam Profile Avatar Detection**: `GetAvatarFilePath` now also tries a `_medium` cache
  variant and a per-account `userdata/<account id>/config/avatar.jpg` fallback before giving
  up, still failing gracefully to no avatar rather than throwing.

## [7.2.3] - 2026-08-29

### Added

- **Real Steam Profile Avatar**: The header account badge now shows the signed-in account's
  actual Steam avatar, read from the local avatar cache, inside a circular frame with a
  subtle outline. Falls back to the plain user glyph when no cached avatar is found.

### Fixed

- **Search Box Focus Ring**: Removed the default rectangular keyboard-focus outline that
  WPF drew on top of every custom-templated control's own rounded border, which is what
  produced the square-cornered "clipping" artifact around a focused search box (and,
  systemically, every other focusable control in the theme).
- **Input Control Polish**: Standardized corner rounding across buttons, text boxes, and
  dropdowns, and aligned the search box's placeholder text with where typed text actually
  starts, removing a one-pixel jump between the two.

## [7.2.2] - 2026-08-29

### Changed

- **Redesigned "More Actions" Menu**: Transformed the utility dropdown into a sleek, modern
  popup panel with dark-theme styling, rounded corners, hover feedback, and clear visual
  hierarchy.

### Removed

- **URI Protocol Handler (`sam://`)**: Completely removed the registry-backed URI scheme,
  fast-path CLI arguments, and related UI toggles to simplify the user experience and reduce
  codebase surface area.

## [7.2.1] - 2026-08-29

### Added

- **Active Steam Profile Badge**: Displays the current Steam account's persona name and
  SteamID64 in the header of both windows.
- **Custom Protocol Handler (`sam://`)**: An opt-in, per-user `sam://game/{appid}` URI
  handler for launching SAM directly from Playnite, LaunchBox, or the Windows Run dialog.

### Changed

- **UI Simplification & Polish**: Redesigned toolbars with clean iconography, a unified
  visual hierarchy, decluttered headers, and improved dark theme spacing.

## [7.2.0] - 2026-08-28

### Added

- **Secret Achievement Revealer**: Hover peek and global toolbar toggle to reveal hidden
  achievement details.
- **Global Rarity Percentages**: Real-time Steam rarity data with gold highlights for
  ultra-rare achievements (< 5%).
- **Advanced Filtering & Sorting**: Sort by A-Z, unlock status, rarity, or hidden status;
  quick-filter by hidden or ultra-rare.
- **Queued Batch Store**: Sequential unlock store queue with live status-bar progress and
  cancellation support.
- **Snapshot Export/Import**: Export and restore achievements/statistics state to/from JSON
  or CSV backup files.

## [7.1.2] - UX Polish, Keyboard Shortcuts & Accessibility Pass

### Added

- Keyboard shortcuts: `Ctrl+F` focuses search, `Esc` clears it, `F5` refreshes/reloads,
  `Ctrl+S` stores pending changes (achievement manager), and `Ctrl+Enter` launches the
  selected game (picker). Handled window-wide so they work regardless of which control
  currently has focus.
- Access keys (`Alt+`) on the achievement manager's tab headers and on the primary,
  clearly-labeled toolbar buttons in both windows.
- Non-blocking, dismissible notification banners with an optional Retry action, replacing
  blocking `MessageBox` dialogs for transient errors and store/info confirmations. Dialogs
  that gate a decision (unsaved-changes-on-close, the three-step stat reset confirmation)
  are unchanged.
- A search/filter match count in the achievement manager's status bar ("Showing 12 of 45
  achievements"), matching the game picker's existing behavior.
- Up/Down arrow-key traversal of the achievement and statistic lists, including across
  virtualized-container recycling boundaries.
- `AutomationProperties.Name` on icon-only controls and the per-row unlock checkbox, and
  `AutomationProperties.LiveSetting` on both status bars and the notification banner, for
  screen reader users.
- Root `Directory.Build.props` centralizing the MSBuild properties shared by all six
  projects (target framework, language version, platform, versioning, repository metadata).
- Root `.editorconfig` codifying the project's existing code style.

### Changed

- `ListBoxItem.Row` is keyboard-focusable again, with a focus indicator that is deliberately
  distinct from a selection highlight, since these rows are browsed rather than picked from.

### Removed

- The obsolete, FxCop-era `GlobalSuppressions.cs` — no analyzer in the current toolchain
  ever read it.
- The unused `PercentageToWidthConverter`.

### Fixed

- `NativeStrings` is now declared `static` (it only ever held static members).
- `VirtualizingWrapPanel.SetHorizontalOffset` is now documented to explain why its
  parameter is intentionally ignored, rather than reading as an oversight.

## [7.1.1] - Performance Offloading & Cache Resilience

### Added

- The asset cache now distinguishes a transient network failure (timeout, dropped
  connection, a 5xx status) from a permanent one (404), retrying the former automatically
  after a short delay instead of blocking that asset for the rest of the session.
- Cache folder resolution now proves a candidate directory is genuinely writable with an
  actual temporary-file write, rather than trusting `Directory.Exists`/`CreateDirectory`
  alone, which can succeed against a directory the process cannot actually write into.

### Changed

- Image decoding now runs with `ConfigureAwait(false)`, avoiding an unnecessary hop back to
  the UI thread partway through a cache miss.
- `VirtualizingWrapPanel` realizes a one-row overscan buffer above and below the visible
  viewport, reducing container churn during fast scrolling.
- `ImageSourceCache.Store` now returns whichever instance actually won a race between two
  concurrent decodes of the same identity, so every caller ends up sharing one bitmap
  instead of each holding an uncounted copy.
- Reloading the achievement manager now diffs the incoming schema against the existing view
  models by id and updates them in place, rather than rebuilding the achievement and
  statistic lists from scratch on every reload.

## [7.1.0] - Critical Data Safety & Parser Hardening

### Fixed

- An unsolicited `UserStatsReceived` callback — Steam can redeliver this on its own
  schedule, not only in response to a request the app made — no longer silently discards a
  pending, unstored achievement or statistic edit.
- Achievement callbacks are now filtered strictly by the reported AppId.
- The stat schema parser skips a stat of an unrecognized type instead of failing the whole
  parse over it.
- Binary KeyValue parsing now caps recursion depth, preventing a stack overflow from a
  malformed or adversarial file.
- The Steam callback pump now runs at input priority, so it stays responsive rather than
  being starved by lower-priority work.

## [7.0.0] - Complete .NET 8 / WPF Architecture Rewrite

### Added

- Full rewrite onto .NET 8 and C# 12, replacing the legacy WinForms / .NET Framework 3.5
  codebase.
- Clean MVVM separation across six projects: `SAM.API`, `SAM.Core`, `SAM.UI`,
  `SAM.Picker`, `SAM.Game`, and `SAM.Tests`.
- Native interop with Steam's 32-bit `steamclient.dll` matching its `ThisCall` calling
  convention.
- A dark-themed WPF interface with a custom title bar.
- An LRU, byte-budget-bounded image cache for game capsule art and achievement icons.
- An unkillable Steam callback pump: a fault raised by one subscriber no longer breaks
  callback delivery for the rest of the session.
- Automatic Steam pipe disconnection detection that gates destructive commands once the
  connection is lost.

[Unreleased]: https://github.com/k0ishiii/SteamAchievementManager/compare/v8.2.0...HEAD
[8.2.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v8.1.0...v8.2.0
[8.1.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v8.0.0...v8.1.0
[8.0.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.2.4...v8.0.0
[7.2.4]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.2.3...v7.2.4
[7.2.3]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.2.2...v7.2.3
[7.2.2]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.2.1...v7.2.2
[7.2.1]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.2.0...v7.2.1
[7.2.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.1.2...v7.2.0
[7.1.2]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.1.1...v7.1.2
[7.1.1]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.1.0...v7.1.1
[7.1.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v7.0.0...v7.1.0
[7.0.0]: https://github.com/k0ishiii/SteamAchievementManager/releases/tag/v7.0.0
