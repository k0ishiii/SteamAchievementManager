# Project status

Single source of truth for where the project stands. Update it after every milestone; keep it short.

## Release
- **Current release:** v9.0.0 (2026-12-09), the first on .NET 10. Tag `v9.0.0` (annotated) on
  `7b27bdaacb6497a846dff40a490cc145c2cf6d21`, where CI passed for the pull request and for the push to `master`;
  `SteamAchievementManager-9.0.0-win-x86.zip`, 837,671 bytes, SHA-256
  `f0f31b413d0111939c3cf3ae3880ff651ca1684b3aab34254eb692d6aff14ae8`. Downloaded again into an empty folder: the
  hash matches the `.sha256` file and GitHub's digest, the 15 files are the ones checked before publishing, and
  both programs start against the signed-in account and exit with code 0.
- **Previous release:** v8.3.0 (2026-12-05), the last on .NET 8. Tag `v8.3.0` (annotated) on
  `bcc0c843641b77b6b0c1a05c1847af1927941013`; `SteamAchievementManager-8.3.0-win-x86.zip`, 740,335 bytes, SHA-256
  `669005725c811051249fcaac7d0dc84fe63687288cc72a40241bf310243a8374`. Checked unchanged on 2026-12-09.

## Repository
- `k0ishiii/SteamAchievementManager`: private, not a fork, default branch `master`, zlib licence detected.
- About: *A clean, lightweight Windows app for managing Steam achievements and stats.*; topics `dotnet`, `steam`,
  `steam-achievements`, `windows`, `wpf`; no homepage; the Projects tab is off (there were none). Every release,
  7.0.0 to 9.0.0, is titled `Steam Achievement Manager <v>` with the same short notes (`RELEASE_PROCESS.md`);
  their tags and assets are unchanged (2026-12-09).
- `.github` holds two files. `workflows/ci.yml` builds Debug and Release for x86, checks the packages for known
  vulnerabilities and runs the tests (SteamReal left out) on every pull request and push to `master`.
  `dependabot.yml` opens weekly NuGet and monthly Actions update pull requests, which that CI then checks.
- Commit identity: repo-local `k0ishiii <252563615+k0ishiii@users.noreply.github.com>`. No AI co-author trailers,
  no AI collaborators; the owner is the only collaborator.
- On: Issues (`security` label for SECURITY.md reports), Dependabot alerts, security updates and version
  updates, Actions limited to GitHub-owned actions with read-only workflow tokens (DECISIONS 20).
- Not available to a private repository on the Free plan: branch protection and rulesets, secret scanning and
  push protection, private vulnerability reporting and security advisories, code scanning. Substitutes: CI on
  every pull request, `gitleaks` before every commit and release, the reporting route in `SECURITY.md`.

## Completed for 9.0.0
| Area | Result |
|---|---|
| Runtime | .NET 10 LTS, still x86 and framework-dependent, C# 12 (DECISIONS 21); the same code still builds for .NET 8 |
| Account | name and avatar read from the running Steam client, no Steam file opened and nothing downloaded; sign-out and account switches shown within two seconds (DECISIONS 22) |
| Performance | measured first; game list read forward-only, the scan's status line throttled, ReadyToRun, tiered PGO off (DECISIONS 23). Against 8.3.0 in `CHANGELOG.md` |
| Security | Windows DLLs from System32 only; no account files read; `gitleaks` clean over the whole history; no vulnerable packages |
| Real Steam | the whole SteamReal suite passed on the .NET 10 build against Spacewar, every write undone and read back (`STEAM_INTEGRATION.md` ledger) |
| Repository | AI files, dormant CI and committed archives removed (pull request 14); automatic deletion of merged branches turned on (2026-12-09) |
| Documentation | README shortened; release process, testing (start-up measurement), known issues and this file brought up to date |

## Known limitations
- `KNOWN_ISSUES.md`: KI-3 (callback payload size unchecked), KI-6 (150 % scaling not yet seen on screen), KI-7 (a
  game storing at the same moment as SAM shares Steam's verdict).
- Each window appears about 70 ms later than in 8.3.0. That is .NET 10's own cost: built from the same code, SAM
  opened its windows 77 ms sooner on .NET 8 (`CHANGELOG.md`, 9.0.0).
- No `global.json`: a local build uses the newest SDK installed to target .NET 10 (11.0.101 built the 9.0.0
  package); CI uses the newest x86 .NET 10 SDK (10.0.405 for 9.0.0). Both pass the full suite.
- Archives published before 8.3.0, and the Git history up to then, name the folder they were built in
  (DECISIONS 17, `KNOWN_ISSUES.md`).

## Remaining technical work
1. KI-6: look at both windows once at 150 % display scaling.
2. KI-3: record the payload size real Steam sends for each callback SAM handles, then check it before marshalling.

## Deferred: owner decisions
- Visibility stays private. Making the repository public would make code scanning, secret scanning, push
  protection, private vulnerability reporting and branch protection available; `SECURITY.md` says what to change
  first.
- Assembly metadata keeps the upstream values (`Company` and `Authors` Gibbed, `RepositoryUrl` the upstream
  repository). Changing them is a question of attribution, not of correctness.
- Branches merged before automatic deletion was turned on are kept, locally and on GitHub: deleting them needs the
  owner's approval.
- Account checks the CLI token cannot read (two-factor methods, SSH and signing keys, OAuth apps, personal access
  tokens, e-mail settings) are done by hand in the GitHub settings pages.
