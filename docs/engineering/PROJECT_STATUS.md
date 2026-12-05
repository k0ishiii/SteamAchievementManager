# Project status

Single source of truth for where the project stands. Update it after every milestone; keep it short.

## Release status
- **Version:** 8.3.0, prepared on `release/8.3.0` (pull request 7), not yet tagged. Last release: v8.2.0
  (2026-09-26).
- **Package:** `release-assets/SteamAchievementManager-8.3.0-win-x86.zip` and its `.sha256`, rebuilt for the final
  8.3.0 content.
- **Build and tests (2026-12-05):** Debug and Release build with 0 warnings and 0 errors; 609 passed, 8 skipped
  (SteamReal, opt-in), 0 failed. CI runs on the x86 .NET 8 SDK.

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
| Audit and fixes | account-switch guard, reset verdict, one window per game, toolbar layout, text box padding, tab automation, accessible names, status and message wording, BinaryFormatter off, release builds without local paths, windows kept inside the work area |
| Tests | categories Unit, Integration, UI, Performance, Release, SteamReal; controlled mutation checks; two timing-sensitive tests made robust against stalled CI runners |
| CI | x86 SDK checked by `dotnet --info`; Debug and Release builds; vulnerable-package check; SteamReal excluded; actions pinned by commit |
| Real validation | Spacewar (480) ledger in `STEAM_INTEGRATION.md`, every write undone and read back; both windows checked on screen at minimum and default sizes |
| Reviews | independent code and security reviews; confirmed findings fixed with tests, the rest recorded in `DECISIONS.md` |
| Documentation | README (attribution, download, network use, limitations, reporting), SECURITY.md (private-repository reporting), CHANGELOG corrections, issue templates |

## Outstanding
1. Release v8.3.0: fast-forward `master`, tag, GitHub release, download and re-verify the assets.
2. Move to .NET 10 LTS (KI-8): .NET 8 went out of support on 2026-11-10. A new major version, because users must
   install the .NET 10 Desktop Runtime (x86) instead.
3. After the release, on their own branch: the test packages held back from 8.3.0 (Dependabot pull requests 4 to 6;
   the Test SDK 18 update failed only because CI ran the test host on the wrong .NET). Pull requests 1 to 3 (the
   actions) are superseded by the pins in 8.3.0.

## Known limitations
- `KNOWN_ISSUES.md`: KI-8 (.NET 8 out of support), KI-3 (callback payload size unchecked), KI-6 (150 % scaling
  not yet seen on screen), KI-7 (a game storing at the same moment as SAM shares Steam's verdict).
- No `global.json`: a local build uses the newest SDK installed (11.0.100 on the release machine) to target
  .NET 8; CI uses the x86 SDK 8.0.428. Both pass the full suite.
- Archives published before 8.3.0 name the folder they were built in (DECISIONS 17).

## Deferred: owner decisions
- Visibility stays private. Making the repository public would enable CodeQL, secret scanning, push protection,
  private vulnerability reporting and branch protection; `SECURITY.md` says what to change first.
- Assembly metadata keeps the upstream values (`Company` and `Authors` Gibbed, `RepositoryUrl` the upstream
  repository). Changing them is a question of attribution, not of correctness.
- Automatic deletion of merged branches is off: turning it on deletes branches, which needs the owner's approval.
- Account checks the CLI token cannot read (two-factor methods, SSH and signing keys, OAuth apps, personal access
  tokens, e-mail settings) are done by hand in the GitHub settings pages.
