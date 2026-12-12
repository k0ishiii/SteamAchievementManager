# Project status

Single source of truth for where the project stands. Update it after every milestone; keep it short.

## Release
- **Current release:** v9.1.0 (2026-12-12). Tag `v9.1.0` (annotated) on
  `86b819b4c0053eb83ada83b8cef5ad5f8291e9e6`; `SteamAchievementManager-9.1.0-win-x86.zip`, 872,258 bytes, SHA-256
  `ffbf23233355a7daa88c383125307edb6e33d5487b51f07963ffef276e55dfe7`. `release.ps1` checked and packaged that commit;
  the archive was checked by hand (15 files, the same code as the package tried on screen) before it was tagged
  and published. Downloaded again into an empty folder: the hash matches the `.sha256` file and GitHub's digest,
  the archive is byte-identical to the one checked, and both programs start against the signed-in account and
  exit with code 0.
- **Previous release:** v9.0.0 (2026-12-09), the first on .NET 10, no longer supported (`SECURITY.md`). Tag
  `v9.0.0` (annotated) on `2d0d0440a3a1e25b2d4d0f927b304e562d10165b`; `SteamAchievementManager-9.0.0-win-x86.zip`,
  837,671 bytes, SHA-256 `f0f31b413d0111939c3cf3ae3880ff651ca1684b3aab34254eb692d6aff14ae8`, unchanged.
- **Legacy releases:** 8.0.0 to 8.3.0 need .NET 8, out of support since 2026-11-10; their notes open with a
  legacy notice. v8.3.0 (2026-12-05), the last on .NET 8: tag `v8.3.0` (annotated) on
  `be1dbf14ec97bf1866640707ea9c557434718a9c`; `SteamAchievementManager-8.3.0-win-x86.zip`, 740,335 bytes, SHA-256
  `669005725c811051249fcaac7d0dc84fe63687288cc72a40241bf310243a8374`, unchanged. The 8.0.0 to 8.2.0 download
  files were rebuilt on 2026-12-09 (DECISIONS 25). Releases before 8.0.0 are no longer published (DECISIONS 26).

## Repository
- `k0ishiii/SteamAchievementManager`: public since 2026-12-10, not a fork, default branch `master`, zlib licence
  detected. It was recreated on 2026-12-10 with a history that begins at release 8.0.0 (DECISIONS 27), and holds
  `master` and the six release tags.
- About: *A minimal Windows app for managing Steam achievements and statistics.*; topics `dotnet`, `steam`,
  `steam-achievements`, `windows`, `wpf`; no homepage; Wiki, Projects and Discussions off. The social preview is
  `docs/assets/social-preview.png`, set in the repository settings (GitHub has no API for it). Every release, 8.0.0
  to 9.1.0, is titled `Steam Achievement Manager <v>` with the same short notes (`RELEASE_PROCESS.md`).
- `.github` holds two files. `workflows/ci.yml` builds Debug and Release for x86, checks the packages for known
  vulnerabilities and runs the tests (SteamReal left out) on every pull request and push to `master`.
  `dependabot.yml` opens weekly NuGet and monthly Actions update pull requests, which that CI then checks.
- Commit identity: repo-local `k0ishiii <252563615+k0ishiii@users.noreply.github.com>`. No AI co-author trailers,
  no AI collaborators; the owner is the only collaborator.
- On: Issues; Dependabot alerts, security updates and version updates; secret scanning and push protection;
  private vulnerability reporting, the only route in `SECURITY.md`; code scanning's default setup (CodeQL); a
  ruleset on `master` that blocks deletion and force pushes and requires the CI checks; Actions limited to
  GitHub-owned actions with read-only workflow tokens (DECISIONS 20), with approval for workflows from first-time
  contributors; automatic deletion of merged branches. `gitleaks` still runs before every commit and release.

## Completed for 9.1.0
Prompted by a tester: both windows slow to start, no way to remove games from the list, PENDING unclear, no way
to check the security features.

| Area | Result |
|---|---|
| Performance | measured against 9.0.0 first (`TESTING.md`). The picker lists the games it already knows at once: 0.75 s after the start instead of 2.33 s (DECISIONS 28). The manager asks Steam before its window exists: achievements after 0.70 s instead of 0.98 s, rarity after 0.77 s instead of 1.50 s (DECISIONS 31) |
| Hidden games | *Hide from Picker* (card menu or <kbd>Delete</kbd>), Undo, a *Hidden games* dialog to unhide one or all; a local settings file that is never written over when unreadable (DECISIONS 29) |
| Store states | NOT STORED, STORING…, STORE FAILED and UNCONFIRMED replace PENDING; rarity reads as a share of players (DECISIONS 30) |
| Security | `docs/SECURITY-TESTING.md`: protections, checks for users without programming, automated tests and CI, limits; both new files parsed strictly with size caps |
| Tests | 805 (796 run by CI, 9 SteamReal); settings kept out of the profile like the caches; 18 deliberate breakages of the new safeguards, each caught |
| Release | pull request 2, fast-forwarded onto `master` once its checks passed; tag and release above |
| On screen | the packaged picker checked at its default and minimum size, the achievement window at its default size; this found tooltips cut off at 420 units, and focus lost after unhiding the last game from the status bar's button, both fixed with a test that failed first |

## Completed for 9.0.0
| Area | Result |
|---|---|
| Runtime | .NET 10 LTS, still x86 and framework-dependent, C# 12 (DECISIONS 21); the same code still builds for .NET 8 |
| Account | name and avatar read from the running Steam client, no Steam file opened and nothing downloaded; sign-out and account switches shown within two seconds (DECISIONS 22) |
| Performance | measured first; game list read forward-only, the scan's status line throttled, ReadyToRun, tiered PGO off (DECISIONS 23). Against 8.3.0 in `CHANGELOG.md` |
| Security | Windows DLLs from System32 only; no account files read; `gitleaks` clean over the whole history; no vulnerable packages |
| Real Steam | the whole SteamReal suite passed on the .NET 10 build against Spacewar, every write undone and read back (`STEAM_INTEGRATION.md` ledger) |
| Repository | AI files, dormant CI and committed archives removed (pull request 14 of the private repository); automatic deletion of merged branches turned on (2026-12-09) |
| Documentation | README shortened; release process, testing (start-up measurement), known issues and this file brought up to date |

## Completed for the public launch (2026-12-10)
| Area | Result |
|---|---|
| History | rewritten before going public: personal information replaced, committed archives and binaries removed; the upstream commits keep their hashes and signatures, and every author and date is kept (DECISIONS 24) |
| Releases | 7.0.0 to 8.2.0 download files rebuilt and compared with the originals file by file; legacy notices on 7.0.0 to 8.3.0; 9.0.0 is the latest release (DECISIONS 25) |
| Presentation | README rebuilt around a screenshot of SAM 9.0.0 on Spacewar, account badge masked; social preview, About and topics |
| Security | private vulnerability reporting, secret scanning, push protection, CodeQL default setup, ruleset on `master` |

## Completed in maintenance (2026-12-10)
| Area | Result |
|---|---|
| Releases | 7.0.0 to 7.2.4 removed: releases, download files and tags (DECISIONS 26) |
| Tests | every cache of a test run in a folder of its own; the user's `%AppData%\SAM` untouched by a full run (`TESTING.md`) |
| Dependencies | `Microsoft.NET.Test.Sdk` 18.13.0, tests only (Dependabot) |
| History | repository recreated with a history that begins at 8.0.0; tags and releases kept, same files (DECISIONS 27) |

## Known limitations
- `KNOWN_ISSUES.md`: KI-3 (callback payload size unchecked), KI-6 (150 % scaling not yet seen on screen), KI-7 (a
  game storing at the same moment as SAM shares Steam's verdict).
- Each window appears about 70 ms later than in 8.3.0. That is .NET 10's own cost: built from the same code, SAM
  opened its windows 77 ms sooner on .NET 8 (`CHANGELOG.md`, 9.0.0).
- No `global.json`: a local build uses the newest SDK installed to target .NET 10 (11.0.101 built the 9.0.0
  and 9.1.0 packages); CI uses the newest x86 .NET 10 SDK (10.0.405 for both). Both pass the full suite.

## Remaining technical work
1. KI-6: look at both windows once at 150 % display scaling.
2. KI-3: record the payload size real Steam sends for each callback SAM handles, then check it before marshalling.

## Deferred: owner decisions
- Assembly metadata keeps the upstream values (`Company` and `Authors` Gibbed, `RepositoryUrl` the upstream
  repository). Changing them is a question of attribution, not of correctness.
- The private repository's branches, all merged into `master`, and its pull requests were not carried over to the
  public one.
- Account checks the CLI token cannot read (two-factor methods, SSH and signing keys, OAuth apps, personal access
  tokens, e-mail settings) are done by hand in the GitHub settings pages.
