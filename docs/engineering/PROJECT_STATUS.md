# Project status

Single source of truth for where the project stands. Update it after every milestone; keep it short.

- **Version:** 8.3.0 (prepared, not yet released). Last release: v8.2.0 (2026-09-26).
- **Repository:** `k0ishiii/SteamAchievementManager` (private, id 1348297642, not a fork). Default branch `master`.
- **Commit identity:** repo-local `k0ishiii <252563615+k0ishiii@users.noreply.github.com>`. No AI
  co-author trailers, no AI collaborators.
- **Build/tests (2026-12-05, Debug and Release):** 0 warnings, 0 errors; 605 passed, 8 skipped (SteamReal, opt-in), 0 failed.
  The SteamReal tests were run on request against Spacewar (480) and passed (the reset test on 2026-12-04, with the others); the
  integer-statistic round trip had nothing to change there, as every Spacewar statistic is increment-only.

## 2026-12 campaign (ownership, tooling, real validation, release)

| Stage | State | Notes |
|---|---|---|
| 1 Discovery | done | v8.3.0 work was uncommitted on `master`; Steam installed |
| 2 Claude Code setup | done | `CLAUDE.md`, `.claude/settings.json`, skills `sam-steam-integration`, `sam-testing`, `sam-release`; `CLAUDE_CODE_ENVIRONMENT.md` |
| 3 GitHub ownership | in progress | remote and docs point to `k0ishiii`; private on the Free plan, so no branch protection, rulesets or code scanning: CodeQL runs only if the repository is made public |
| 4 Project knowledge | done | `docs/engineering/`: status, architecture, testing, Steam integration, release process, decisions, known issues |
| 5-6 Audit and fixes | done | account-switch guard, reset verdict, one window per game, toolbar layout, text box padding, tab automation, accessible names, status and message wording, BinaryFormatter off |
| 7 Test infrastructure | done | categories Unit, Integration, UI, Performance, Release, SteamReal; controlled mutation checks; CI: Debug and Release builds, vulnerability check, SteamReal excluded |
| 8 Real validation | done | ledger in `STEAM_INTEGRATION.md`; both windows checked on screen at minimum and default sizes; 150 % scaling not checked (KI-6) |
| 9 Independent review | done | two independent reviews (code and security); confirmed findings fixed with tests and mutation checks, the rest recorded with reasons in `DECISIONS.md` (15-17) |
| 10 Release v8.3.0 | in progress | branch, CI, tag, GitHub release, asset re-verification |

## Next steps
1. Package, verify, commit on `release/8.3.0`, pull request, CI, tag, GitHub release, re-verify the assets.
2. Open items: `KNOWN_ISSUES.md`.
