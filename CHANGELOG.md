# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this
project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Internal / Engineering

- The repository is public. Its history was rewritten first, to remove personal information, and the download
  files of 7.0.0 to 8.2.0 were rebuilt from the same source without the folder they used to name. The notes of
  every release before 9.0.0 now mark it as a legacy release that needs .NET 8.
- The README is rebuilt around a screenshot of SAM 9.0.0, and `SECURITY.md` takes reports only through GitHub's
  private vulnerability reporting.
- Every GitHub release, back to 7.0.0, has the same title (`Steam Achievement Manager <version>`) and the same
  short notes: what's new, requirements, downloads. `release.ps1` takes *What's new* from the `### Highlights`
  list at the top of the version's section here.
- The README is shorter; two ReSharper settings files inherited from the upstream project are removed; and
  `.gitignore` also keeps out local secrets, editor leftovers and AI tool settings.

## [9.0.0] - 2026-12-09

### Highlights

- SAM runs on .NET 10, Microsoft's long-term support release.
- The account badge reads your name and avatar from the Steam client, and follows changes while SAM is open.
- Signing out or switching Steam accounts shows within two seconds.
- The picker starts with less than half the memory allocations, and less CPU.
- SAM loads Windows system libraries only from System32.

### Changed

- **SAM runs on .NET 10**, the current long-term-support release, supported by Microsoft until
  November 2028. .NET 8, which 8.3.0 and earlier need, went out of support on 10 November 2026.
  Install the .NET 10 Desktop Runtime (x86); SAM no longer uses the .NET 8 one. The newer runtime
  takes longer to open a window: each of SAM's windows appears about 70 ms later than in 8.3.0.
  Built from the same code, SAM opened its windows 77 ms sooner on .NET 8 than on .NET 10 (median of
  10 paired starts, later on .NET 10 in all 10), so this is the runtime's cost, not SAM's.
- **The account badge reads the account from Steam itself.** The persona name and avatar come from
  the running Steam client and follow a rename or a new avatar while SAM is open, instead of from
  `loginusers.vdf`, Steam's avatar cache and its content servers. The chip shows the name; the
  SteamID64 moved to its tooltip.
- **Signing out or switching accounts shows at once.** Both windows check the signed-in account
  every second. Signed out, the badge says so until the same account is back; signed in to another
  account, both windows go offline and ask for a restart, since everything on screen belongs to the
  first account. One odd reading is not enough: the change has to be seen twice in a row.

### Improved

- **The picker does less work to start.** It reads the 97,000-game list in one forward pass instead
  of building a document tree from it, updates the ownership count ten times a second instead of
  about 180 times per start, and both programs ship precompiled (ReadyToRun) with tiered PGO off.
  Against 8.3.0 on the same machine, 12 alternating starts each (medians): the game list is ready
  after 2.43 s instead of 2.49 s (90th percentile 2.47 s against 2.54 s, worst 2.69 s against
  2.57 s), with 7.0 MB of managed allocations instead of 16.0 MB, one garbage collection instead of
  two, and 1.73 s of CPU instead of 1.85 s. Three seconds later the picker holds 114.6 MB of working
  set instead of 128.9 MB. The game window allocates 4.97 MB instead of 5.17 MB and reads a game's
  schema in 9 ms instead of 22.

### Security

- SAM's own calls into Windows (`kernel32`, `user32` and `dwmapi`) load those DLLs from System32 only; .NET
  used to look in SAM's folder first. This is defence in depth: Windows itself also trusts the folder a program
  starts from, so SAM, like any program, belongs in a folder of its own.
- The account badge no longer opens `loginusers.vdf` or Steam's avatar cache, or downloads an avatar: the
  account's name and picture stay in memory, and the text parser that read that file is removed.

### Internal / Engineering

- The game list reader keeps the XPath reader it replaced as its reference in `GameCatalogTests`: 49
  hand-picked and 3,000 random documents, valid and damaged, must read the same, and a 100,000-game
  list must cost under 2 MB of allocations. `GameLibraryViewModelTests` checks that the scan's status
  line changes at most every 100 ms while the scan still yields after every slice. Each test was
  shown to fail against a deliberately broken copy of the code. How start-up is measured:
  `docs/engineering/TESTING.md`.
- The SteamReal suite passed on the .NET 10 build against Spacewar; every write was undone and read
  back (`docs/engineering/STEAM_INTEGRATION.md`, test ledger).
- `SteamFriends017` (persona name, medium avatar) and the `PersonaStateChange` and `AvatarImageLoaded`
  callbacks, checked against Steamworks SDK 1.61 and Proton 10.0. `SteamInteropTests` pins their layouts and
  calls the wrapper through native stand-ins in its vtable; `SteamAccountViewModelTests`, `SteamAvatarTests`
  and `ActiveAccountBadgeTests` cover every account state, each checked by a mutation that breaks it.
- `NativeImportTests` checks that every P/Invoke is held to System32 and still binds, without calling the
  imports that load Steam. `TESTING.md` describes the strict analyzer pass and why each remaining finding
  stays.
- The slow-download test failed twice in CI: with other tests running beside it, a gap meant to last 100 ms
  lasted more than 2.9 s. `HttpDownloaderTests` now runs alone, after every other test (`TimingCollection`),
  and the test notes when its server sent each part: a run whose gaps a stall pushed past half the deadline is
  repeated, three runs at most, while a download that fails with every gap short still fails it at once.

## [8.3.0] - 2026-12-05

A correctness release from a third audit, looking hardest at the moment between asking Steam to
store and Steam answering, then checked against the real Steam client and on screen. Every defect
below was reproduced by a test before it was fixed; the suite grew from 519 to 609 tests.

8.3.0 still runs on .NET 8, which Microsoft stopped supporting on 10 November 2026; install the
last .NET 8 update (8.0.34). Moving to .NET 10 is the open item KI-8.

### Fixed

- **Signing in to another Steam account while SAM was open went unnoticed.** The window kept
  showing the first account, and a store would have written to the one now signed in. SAM now
  checks the account before every write and before showing values Steam sends; after a switch it
  writes nothing more and says why.
- **Reset all stats could confirm a store sent right after it.** Steam answers a reset the way it
  answers a store, and that answer could be taken for the next store's. It is now set aside.
- **A second window for the same game could take the first window's answer from Steam as its
  own.** Steam answers every connection to a game, and they all share one set of unsaved values.
  Opening a game that already has a window now brings that window forward instead, and if SAM
  cannot tell whether the game is already open, it says so rather than open a second window.
- **Toolbars lost controls in narrower windows.** Below about 1,000 pixels wide the picker's
  search box shrank, at its default size it was already cut short, and at its minimum width it
  vanished while *Refresh* slid off the edge. The achievement window's search box was left room
  for its icon only. Groups that no longer fit now move to a second line, and nothing is cut off.
- **Typed search text started well to the right of its placeholder**: the text boxes applied
  their padding twice.
- **Screen readers could not reach what is on the Achievements and Statistics tabs**, and read
  *Store changes*, *Reload*, *Unlock all* and every other button with an icon as an unnamed button.
  They are all named now, and a hidden achievement is read out as hidden, not by its real name.
- **The status bar counted achievements while the Statistics tab was open.** It now counts what
  the open tab shows.
- **Messages said "1 games" and "Stored 1 achievements and 0 statistics."** Counts now take the
  right number and leave out a kind with nothing in it: *Stored 1 achievement.*
- **Store gradually showed hidden achievements' real names in the status bar** while the list
  kept them hidden. The status bar now names them as the list does.

- **A change made while Steam was confirming a store was reported as stored.** The screen stays
  usable while a store waits for Steam's answer, and a value typed or a box ticked in that
  moment -- Ctrl+S in the middle of typing is enough -- was marked as stored when the answer
  arrived, although it had never been sent. With nothing then left pending, no later store sent
  it either. SAM now accepts exactly what each store sent; anything changed since stays pending.
- **Store gradually reported achievements as stored before Steam had confirmed them.** It now
  waits for Steam's answer on each achievement before sending the next, as the README always
  said it did. An achievement Steam refuses stays pending -- it used to be shown as stored, and
  the reload after the refusal then dropped the change -- and nothing after it is sent.
- **A store Steam never answered left the window busy for the rest of the session**, with every
  command disabled. After 30 seconds it is now reported as unconfirmed, Steam's values are read
  again, and the changes stay pending. Should its answer still turn up, it is not mistaken for
  the answer to whatever store comes next.
- **A gradual store sent changes you had already put back.** It works through what was pending
  when it started; an achievement you untick again before its turn is now skipped instead of
  being written and counted as stored.
- **Steam going away did not stop a gradual store.** It went on sending its remaining
  achievements into a connection that could no longer answer, then reported success. It now
  stops at once.
- **A gradual store that failed hid its own error**: its completion message replaced the error
  in the banner. The error is now what you see, with how many achievements went through first.
- **Statistics Steam re-sent while a store was being confirmed were read as already stored**, so
  if Steam then refused the store, the reload that followed lost the changes -- under a message
  saying they were still pending. Such a delivery now waits for Steam's answer to the store.
- **Importing a snapshot got around "I understand that editing statistics can break games".**
  With the box unticked, an import still staged statistic changes -- into editors that could not
  then be changed back -- and the next store wrote them. Statistics are now imported only with the
  box ticked, and the import says how many it left out and why.
- **Importing a snapshot that changed a protected statistic blocked every store** until a reload
  happened to clear it. Protected statistics are now skipped, as protected achievements already
  were.
- **The Statistics tab had no search box**, though the search filters both lists: Ctrl+F did
  nothing there, and a search typed on the Achievements tab silently hid statistics. Both tabs
  now show the same search.
- **The cached game list was never refreshed.** Once more than 12 hours old it was downloaded
  again on every start, but the new copy never replaced the old one -- so offline, the first
  list ever downloaded was all there was.
- **Reset all stats could be sent after Steam had gone away** while its three questions were on
  screen. It is now refused, with a message saying nothing was reset.
- **The picker froze while it checked which games you own.** It did not repaint, take input or
  notice Steam disconnecting until the whole catalogue had been checked; it now stays responsive
  throughout.
- **Names and artwork Steam filled in late could go unshown.** SAM misread the notification Steam
  sends for them, and dropped some of them.
- **Closing while a store was still being confirmed** warned that the changes "have not been
  stored", which in the likely case was untrue. The prompt now says what closing would actually
  lose, including when a gradual store is still running.
- **An app ID out of range in the downloaded game list** wrapped round to a different, real app;
  such an entry is now skipped.
- **The cache clean-up could delete a download that was being written** at that moment, so it
  was not cached.
- **A window larger than the screen opened partly off it.** Both windows open centred at a set
  size, and on a small or highly scaled display (a 1080p screen at 150 % leaves about 1280 by
  688) the title bar ended up above the top of the screen, out of reach. A window that does not
  fit is now shrunk to the work area of its screen, never below its minimum size, and centred.

### Changed

- **Confirmations close on their own.** A message such as *Stored 3 achievements* closes after a
  few seconds -- it is only true of the moment it was raised -- and stays while the pointer or
  the keyboard is on it. Errors and warnings, including an import that had to leave something
  out, still wait to be dismissed.
- **A card with a change waiting to be stored says so**: a *PENDING* label, whose tooltip says
  whether it will unlock or lock, beside the coloured border that used to be the only sign.
- **The picker says when it is opening a game**, and a second request to open the same game
  within three seconds -- the double-click that seemed not to have worked -- no longer opens it
  twice. A launch that failed can be retried at once.
- **In the picker, *Manage achievements* is the highlighted button**, since opening a game is
  what the window is for; *Refresh* is an ordinary one.
- **Muted and error text are slightly lighter**, so both reach WCAG AA contrast (4.5:1) on every
  background in the theme.
- **An import refuses a file far too large to be a snapshot** (over 16 MB) instead of reading it.

### Security

- BinaryFormatter is switched off (`EnableUnsafeBinaryFormatterSerialization`). WPF leaves it on
  for old clipboard and drag-and-drop formats; SAM never used it. Copying and pasting text still
  works, checked by hand.
- **The released assemblies named the folder they were built in**, including the Windows account
  name of whoever built the release. Release builds now record their paths relative to the
  repository, and the release script refuses a package that names a folder of the machine that
  built it. Archives of earlier versions are unchanged.

### Internal / Engineering

- Checked against the real Steam client on Spacewar (app 480), Valve's public test app: unlocking
  and locking from the window, Steam's answers, increment-only statistics, every kind of reset
  (each answered exactly once), and two connections to one game. Each write was undone and read back; the record is in
  `docs/engineering/STEAM_INTEGRATION.md`.
- Tests carry a category (Unit, Integration, UI, Performance, Release, SteamReal). The SteamReal
  tests use the real Steam client and run only when `SAM_STEAM_REAL=1` is set; CI never sets it.
  A Release test checks that every version reference agrees, and a Performance test times the
  picker's search on a 20,000-game library (about 6 ms per change).
- CI also builds the Debug configuration and checks NuGet packages for known vulnerabilities, and
  CodeQL runs only while the repository is public, where code scanning is available.
- The AppVeyor configuration, inherited from the upstream project and building nothing here, was
  removed, and so was an icon file nothing referenced (`SAM.API/Pink.ico`).
- The workflows pin every action to a commit, and their checkout keeps no token. The release
  script leaves the SteamReal tests out by name, refuses to commit untracked screenshots, key and
  environment files or local tool settings, requires the GitHub no-reply address as the commit
  email, and checks the archive again just before uploading it.
- Engineering notes for maintainers are in `docs/engineering/`.
- CI builds and tests on the x86 .NET 8 SDK. It used to ask its setup action for an x86 runtime
  through an input that version ignores, so the 32-bit test host ran on whatever x86 .NET the
  runner image happened to carry.
- Two timing-sensitive tests no longer depend on the runner keeping time: a busy CI runner
  stalled one for 1.7 s. The gradual-store cancellation test waits for the first item's verdict
  instead of a fixed delay, and the slow-download test leaves a wide margin and checks it held.

- `UserStatsReceived` reads the account's steam id from offset 12. 8.2.0 moved it to 16 on the
  reasoning that a 64-bit value is 8-aligned, but Steam declares `CSteamID` with 1-byte packing;
  the Steamworks SDK header and Proton's generated Windows layout agree. Nothing reads the field,
  so nothing visible changes.
- Every vtable slot SAM calls on its six Steam interfaces -- including all seven that write -- was
  checked against the Steamworks SDK headers and Proton's Windows ABI, and matches.
- Ordinary and gradual stores now go through one confirmation path, with at most one answer
  owed at a time.
- The launchers release the process handle of the window they start. Two unused interop types
  were removed.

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

## [7.1.2] - 2026-08-28

UX polish, keyboard shortcuts and accessibility pass.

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

## [7.1.1] - 2026-08-28

Performance offloading and cache resilience.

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

## [7.1.0] - 2026-08-28

Data safety and parser hardening.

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

## [7.0.0] - 2026-08-28

A rewrite of the upstream project on .NET 8 and WPF.

### Added

- Full rewrite onto .NET 8 and C# 12, replacing the upstream WinForms / .NET Framework 4.8
  codebase (gibbed's Steam Achievement Manager 7.0).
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

[Unreleased]: https://github.com/k0ishiii/SteamAchievementManager/compare/v9.0.0...HEAD
[9.0.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v8.3.0...v9.0.0
[8.3.0]: https://github.com/k0ishiii/SteamAchievementManager/compare/v8.2.0...v8.3.0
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
