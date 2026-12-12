# Verifying SAM's security

How to check, for yourself, that SAM does what it says about safety and privacy. The first part needs no
programming: a downloaded copy, Windows and Steam are enough. The rest is for people who build SAM from source.

SAM reads and changes achievements and statistics through the Steam client running on your computer. Its safety
promises are about that: it changes only what you ask, only on the account the window was opened for, reports a
change as stored only once Steam confirms it, keeps your data on your computer, and contacts nothing beyond the
game list and Steam's artwork servers.

## 1. What SAM protects

| Protection | What it means for you |
|---|---|
| Stored means confirmed | A change is shown as stored only once Steam has answered that it kept exactly what was sent. Until then each card says *NOT STORED*, *STORING…*, *STORE FAILED* or *UNCONFIRMED*. |
| One account per window | Every write is checked against the account the window opened for. If another account signs in to Steam, SAM goes offline and writes nothing more. |
| Nothing written behind your back | Ticking a box or importing a snapshot only stages a change. Nothing reaches Steam until you press *Store changes*. |
| Hiding a game is local | *Hide from Picker* only changes SAM's own list on this computer. Steam, your library and the game are not touched. |
| Untrusted files are checked | Steam's cached schemas, the game list, cached files, imported snapshots and SAM's own settings are checked against the shape they must have, with size limits, and refused when they do not match. |
| Damaged settings are kept, not lost | A list of hidden games SAM cannot read is set aside as `hidden-games.json.unreadable`, never written over. |
| No network beyond what is needed | SAM contacts `gib.me` for the game list and Steam's content servers for artwork. There is no telemetry, no account and no update check. |
| Windows libraries from System32 | SAM's own calls into Windows load those DLLs from System32 only, never from SAM's folder. |
| The two programs find each other safely | The picker starts the achievement window by its full path beside it, never through the current folder or `PATH`. |
| No personal paths in the download | The released files carry no folder of the machine that built them; the release script refuses to package one that does. |

## 2. Checks anyone can do (no programming)

Each check says what to do and what you should see. If you see something else, report it (section 10).

**A. The download is the one published.** In the folder where you saved the ZIP, open PowerShell and run:

```powershell
(Get-FileHash .\SteamAchievementManager-9.1.0-win-x86.zip -Algorithm SHA256).Hash
```

Open the `.sha256` file from the same release in Notepad. Its first field must equal the hash printed, letter
for letter (case does not matter). GitHub shows the same value as the file's *digest* on the release page.

**B. You have the version you downloaded.** Extract the whole ZIP into a new, empty folder of its own, not the
Steam folder (SAM refuses to start from Steam's own folder). Right-click `SAM.Picker.exe`, *Properties*,
*Details*: the file version is the release's version followed by `.0`, for example `9.1.0.0`. There is no
*Digital Signatures* tab, because SAM is not signed (section 9).

**C. Hiding a game changes nothing in Steam.** In the picker, right-click a game and choose *Hide from Picker*
(or select it and press <kbd>Delete</kbd>). It leaves SAM's list at once and a banner offers *Undo*. Open Steam:
the game is still in your library, installed or not as before. In SAM, *Hidden games* in the status bar lists
it; *Unhide* brings it back. Close and reopen SAM: what you hid is still hidden.

**D. A change is not stored until Steam says so.** Open Spacewar (App ID 480, Valve's test app; add it by its
App ID if it is not listed). Tick an achievement: its card says *NOT STORED*, and the footer counts it as not
stored. Nothing has been sent to Steam: untick it and the badge goes away. Tick it again and press *Store
changes*: the badge says *STORING…* and disappears only when Steam confirms. Untick it and store again to put
Spacewar back as it was.

**E. Another account stops all writing.** With the achievement window open, sign in to Steam with another
account. Within about two seconds both windows go offline and say why, and SAM writes nothing more until it is
started again. (Signing out alone shows on the account badge in the same time.)

**F. What SAM keeps on your computer.** Press <kbd>Win</kbd>+<kbd>R</kbd>, type `%AppData%\SAM` and press Enter.
You find `Cache` (the game list, artwork, and for each account a list of its games, under a name that does not
contain the account) and `Settings\hidden-games.json` (the App IDs you hid). Nothing else. Deleting the folder
is safe: SAM starts as on its first day, with no game hidden.

**G. Where SAM connects.** Open *Resource Monitor* (`resmon`), *Network* tab, and tick `SAM.Picker.exe` and
`SAM.Game.exe`. SAM talks to Steam inside your computer, not over the network, so the connections listed are
only these: the game list from `gib.me` when the picker starts, and artwork and achievement icons from Steam's
content servers (`steamstatic.com`) that are not cached yet. SAM sends nothing in the background.

**H. The source is public.** The code of every release is on GitHub, under the tag of that version, and every
change to `master` must first pass the automated checks of section 4.

## 3. What the automated tests check

`SAM.Tests` runs about 800 tests on every pull request and every change to `master`. None of them reaches Steam
or the network: Steam is replaced by fakes (`SAM.Tests/Fakes.cs`) and downloads by a local server. Each test says
in its summary which mistake it exists to catch. The security-relevant ones:

| Risk | Tests |
|---|---|
| A change reported as stored before Steam confirmed it | `AchievementChangeStateTests`, `AchievementManagerIntegrityTests`, `AchievementManagerViewModelTests` (*…NeverReportedAsStored*, *…OnlyOnceSteamHasConfirmedIt*, late, duplicate and abandoned verdicts) |
| A write reaching another account | `AchievementManagerIntegrityTests` (*…SignedInToAnotherAccount*), `SteamAccountViewModelTests` |
| A protected or server-set value changed | `AchievementManagerViewModelTests` (*BulkCommandsSkipProtectedAchievements*, *ImportSilentlySkipsAProtected…*) |
| Hiding a game touching Steam, or a hidden game lost | `GameLibraryHiddenGamesTests`, `HiddenGameListTests`, `GameLibraryHiddenGamesPersistenceTests` |
| A damaged or locked settings file written over | `HiddenGameListTests` (*ADamagedListIsMovedAside…*, *AListThatCouldNotBeOpenedIsNeverWrittenOver…*) |
| A stale list of owned games showing a game Steam no longer confirms | `GameLibraryKnownGamesTests`, `OwnedGameCacheTests` |
| Hostile schema or binary data (deep nesting, truncation, wrong types) | `KeyValueBinaryReadTests`, `UserGameStatsSchemaLoadTests`, `StreamHelpersTests`, `NativeStringsTests` |
| Hostile game list (DTD, external entities, bad ids) | `GameCatalogTests` |
| Oversized or stalled downloads | `HttpDownloaderTests` |
| Snapshot import: formula injection in CSV, other apps' snapshots, malformed rows | `GameSnapshotSerializerTests`, `AchievementManagerViewModelTests` (*ImportRejects…*) |
| External strings in file paths | `CacheKeyTests`, `DiskAssetCacheTests` |
| DLL loading from SAM's folder | `NativeImportTests` |
| Starting the other program through the current folder or `PATH` | `CompanionExecutableTests`, `GameProcessLauncherTests` |
| Native layouts that do not match Steam's | `SteamInteropTests` |
| Tests touching your real SAM folder | `CacheIsolationTests` (compares `%AppData%\SAM` before and after) |

## 4. What runs on GitHub

| Check | Kind | When |
|---|---|---|
| Build Debug and Release (x86), then the tests without `SteamReal` | automated tests | every pull request and push to `master` (`.github/workflows/ci.yml`); `master` cannot change without it passing |
| `dotnet list package --vulnerable --include-transitive` | dependency scanning | same workflow; fails on any package with a known advisory |
| Dependabot alerts and update pull requests | dependency scanning | weekly for NuGet, monthly for the workflow's actions |
| CodeQL (code scanning, default setup) | static analysis | on pushes and pull requests to `master` |
| Secret scanning with push protection | static analysis | on every push |

The workflow has read-only access to the repository, pins its actions by commit, and keeps no token in its copy
of the code.

## 5. Running the checks locally

From the repository root, with the .NET 10 SDK and the x86 .NET 10 runtime installed:

```powershell
dotnet build SAM.sln -c Release -p:Platform=x86
dotnet test SAM.sln -c Release --no-build --filter "Category!=SteamReal"
dotnet list SAM.sln package --vulnerable --include-transitive
pwsh ./release.ps1 -PackageOnly
```

`release.ps1 -PackageOnly` builds, runs the tests, packages the release into `release-assets/` and checks the
package: every file x86 and of the right version, the .NET 10 Desktop Runtime targeted, no folder of the build
machine inside any file, the ZIP holding exactly the expected files, and its checksum. It publishes nothing.
Maintainers also run `gitleaks` over the repository before each commit and release.

## 6. What success looks like

- The test run ends with a line like `Passed!  - Failed: 0, Passed: 796, Skipped: 0, Total: 796` (9.1.0; the
  numbers are padded with spaces). The filter leaves out the nine `SteamReal` tests, which use the real Steam
  client and run only when you ask for them (section 7).
- The vulnerability check prints no vulnerable package.
- `release.ps1 -PackageOnly` ends with its checksum and no error.
- Your own `%AppData%\SAM` is unchanged by a test run: `CacheIsolationTests` checks this and fails otherwise, so
  close SAM before you start the tests.

## 7. Real Steam, in a controlled way

The `SteamReal` tests use the real Steam client and the signed-in account, so they never run by default, nor on
GitHub. They touch only Spacewar (App ID 480), Valve's public test app: they unlock an achievement and lock it
again, change a statistic and put it back, and read each value back from Steam to check. To run them, start
Steam, sign in to an account you are willing to use for testing, then:

```powershell
$env:SAM_STEAM_REAL = '1'
dotnet test SAM.sln -c Release --no-build --filter "Category=SteamReal"
```

Every real write and its undoing is recorded in `docs/engineering/STEAM_INTEGRATION.md`. Never point these
tests, or any experiment, at a ranked, competitive or multiplayer game.

## 8. Situations covered with fake data

The fakes let the tests produce situations that are hard or unsafe to cause with real Steam: Steam refusing a
store; never answering; answering twice, late, or after the store was given up; disconnecting or switching
account mid-store; a reload arriving while a store waits; a store Steam will not accept at all; a protected
achievement; an account losing a game; a settings file that is damaged, too large, locked by another program or
in a folder that cannot be written; and downloads that are oversized, chunked past their limit or stalled.

## 9. What is not covered

These are known limits, not hidden ones:

- **Steam itself.** SAM trusts the local Steam client's answers. A compromised Steam client or a malicious program
  running as you can do anything SAM can, and more.
- **Other programs on the same game.** Steam shares one copy of a game's values between every program connected
  to it. If the game itself stores while SAM waits for Steam's answer, SAM may take that answer as its own
  (`KNOWN_ISSUES.md`, KI-7). Close the game before using SAM.
- **Callback sizes.** Steam's callback payloads are not checked against their expected size (KI-3).
- **Code signing.** The executables are not signed, so Windows SmartScreen may warn on first start. The SHA-256
  check (section 2, A) is how you know the file is the published one.
- **The game list server** is a third-party service. Its list only decides which games SAM asks Steam about;
  Steam confirms each one before it is shown.
- **Display scaling above 100 %** has not been checked on screen (KI-6).

## 10. Reporting a problem

Report a security problem privately, through GitHub's
[private vulnerability reporting](https://github.com/k0ishiii/SteamAchievementManager/security/advisories/new),
as [SECURITY.md](../SECURITY.md) explains; anything else in the
[issue tracker](https://github.com/k0ishiii/SteamAchievementManager/issues). Say which version you used (the ZIP's
name, or *Properties*, *Details* of `SAM.Picker.exe`), what you did and what you saw. Never include passwords,
Steam login files, tokens or screenshots that show your SteamID64.
