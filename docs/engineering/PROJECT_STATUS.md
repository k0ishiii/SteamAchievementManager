# Project status

Single source of truth for where the project stands. Update it after every milestone; keep it short.

## Release status
- **Latest release:** v8.3.0, published 2026-12-05,
  https://github.com/k0ishiii/SteamAchievementManager/releases/tag/v8.3.0 (marked Latest).
- **Tag:** `v8.3.0`, annotated, on `bcc0c843641b77b6b0c1a05c1847af1927941013`, which `master` was fast-forwarded to.
  CI passed on that commit both as pull request 7 and after the push to `master`.
- **Assets:** `SteamAchievementManager-8.3.0-win-x86.zip`, 740,335 bytes, SHA-256
  `669005725c811051249fcaac7d0dc84fe63687288cc72a40241bf310243a8374`, and its `.sha256` file. Downloaded again
  into an empty folder after publishing: the hash, `sha256sum -c` and the 15 files matched, and both executables
  started.
- **Build and tests of 8.3.0 (2026-12-05):** Debug and Release build with 0 warnings and 0 errors; 609 passed,
  8 skipped (SteamReal, opt-in), 0 failed, locally and in CI on the x86 .NET 8 SDK.
- **Since the release, on `master`:** the test packages (Microsoft.NET.Test.Sdk 18.12.0, xunit 2.9.3,
  xunit.runner.visualstudio 4.0.2) and one interop method renamed (pull request 8); SAM's calls into Windows load
  their DLLs from System32 only (pull request 10), with two new tests, 611 in all; the timing tests run alone after
  the others, and the slow-download test repeats a run that a stall left inconclusive (pull request 11); the move
  to .NET 10 LTS (pull request 9, KI-8), which changes the runtime users install, so the next release is 9.0.0.
  Unreleased.

## Repository
- `k0ishiii/SteamAchievementManager`: private, not a fork, default branch `master`, zlib licence detected.
- Commit identity: repo-local `k0ishiii <252563615+k0ishiii@users.noreply.github.com>`. No AI co-author trailers,
  no AI collaborators; the owner is the only collaborator.
- On: Issues (bug and feature templates; `security` label for SECURITY.md reports), Dependabot alerts, security
  updates and version updates, Actions limited to GitHub-owned actions with read-only workflow tokens
  (DECISIONS 20).
- Not available to a private repository on the Free plan: branch protection and rulesets, secret scanning and
  push protection, private vulnerability reporting and security advisories, code scanning uploads (CodeQL runs
  only if the repository is made public). Substitutes: CI on every pull request, local `gitleaks` before a
  release, the reporting route in `SECURITY.md`.

## Completed (2026-12 campaign)
| Area | Result |
|---|---|
| Ownership and tooling | remote and docs point to `k0ishiii`; `CLAUDE.md`, three project skills, `CLAUDE_CODE_ENVIRONMENT.md` |
| Project knowledge | `docs/engineering/`: status, architecture, testing, Steam integration, release process, decisions, known issues |
| Audit and fixes | account-switch guard, reset verdict, one window per game, toolbar layout, text box padding, tab automation, accessible names, status and message wording, BinaryFormatter off, release builds without local paths, windows kept inside the work area, Windows DLLs from System32 only |
| Tests | categories Unit, Integration, UI, Performance, Release, SteamReal; controlled mutation checks; two timing-sensitive tests made robust against stalled CI runners |
| CI | x86 SDK checked by `dotnet --info`; Debug and Release builds; vulnerable-package check; SteamReal excluded; actions pinned by commit |
| Real validation | Spacewar (480) ledger in `STEAM_INTEGRATION.md`, every write undone and read back; both windows checked on screen at minimum and default sizes |
| Reviews | independent code and security reviews; confirmed findings fixed with tests, the rest recorded in `DECISIONS.md` |
| Documentation | README (attribution, download, network use, limitations, reporting), SECURITY.md (private-repository reporting), CHANGELOG corrections, issue templates |
| Release | v8.3.0 tagged, published and re-verified from a fresh download; `release.ps1` now tags only a commit CI passed on |

## Outstanding
1. Release 9.0.0, the first on .NET 10 (DECISIONS 21). The full suite passes on .NET 10 locally and in CI, and
   the package checks locally. Before it ships: the running app with Steam signed in, the SteamReal tests on
   .NET 10, and the owner's go-ahead for a new major version, since users must install the .NET 10 Desktop
   Runtime (x86) instead of the .NET 8 one.

## Known limitations
- `KNOWN_ISSUES.md`: KI-3 (callback payload size unchecked), KI-6 (150 % scaling not yet seen on screen), KI-7 (a
  game storing at the same moment as SAM shares Steam's verdict). Releases up to 8.3.0 still need .NET 8, out of
  support since 2026-11-10 (KI-8, fixed for the next release).
- No `global.json`: a local build uses the newest SDK installed (11.0.100 on the release machine) to target
  .NET 10; CI uses the newest x86 .NET 10 SDK (10.0.404 at the last run). Both pass the full suite.
- Archives published before 8.3.0 name the folder they were built in (DECISIONS 17).

## Deferred: owner decisions
- Visibility stays private. Making the repository public would enable CodeQL, secret scanning, push protection,
  private vulnerability reporting and branch protection; `SECURITY.md` says what to change first.
- Assembly metadata keeps the upstream values (`Company` and `Authors` Gibbed, `RepositoryUrl` the upstream
  repository). Changing them is a question of attribution, not of correctness.
- Automatic deletion of merged branches is off: turning it on deletes branches, which needs the owner's approval.
- Account checks the CLI token cannot read (two-factor methods, SSH and signing keys, OAuth apps, personal access
  tokens, e-mail settings) are done by hand in the GitHub settings pages.
