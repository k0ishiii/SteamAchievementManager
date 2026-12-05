# Release process

How a SAM release is versioned, built, verified and published. The checklist version is the skill
`.claude/skills/sam-release`. Publishing needs the owner's go-ahead for that release.

## Version
Semantic versioning. One version, named in:
- `Directory.Build.props`: `Version`, and `AssemblyVersion` / `FileVersion` with a fourth part `.0`;
- `release.ps1`: `$Version`;
- `CHANGELOG.md`: the newest section `## [x.y.z] - yyyy-mm-dd`, its compare link and the `[Unreleased]` link;
- `README.md`: the version badge and the archive name in the checksum example.

`ReleaseMetadataTests` (category Release) fails when any of these disagree. Also update by hand: `SECURITY.md`
when a new minor line becomes the supported one.

## Package
```powershell
pwsh ./release.ps1 -PackageOnly
```
Builds Debug and Release for x86, runs the tests (SteamReal left out by name), publishes both shells for
`win-x86` (framework-dependent), merges them into one flat folder and verifies it: the file list, the version
stamped on every assembly, x86 images, runtime configuration, shared assemblies identical between the two shells,
and that no file names the build folder or the user profile. It writes:
- `release-assets/SteamAchievementManager-<v>-win-x86.zip` and `.zip.sha256` (sha256sum format, LF);
- `.release-work/release-notes.md`, the release notes taken from the changelog section (ignored by git).

It deletes other versions' archives from `release-assets/`; the previous release's files stay in git history and
on its GitHub release. `-PackageOnly` makes no commit, tag, push or release.

## Verify before publishing
1. Extract the ZIP into a new empty folder; check that both executables start (Steam may be closed: the picker
   then reports it cannot reach Steam) and the files match the archive layout in `README.md`.
2. `Get-FileHash <zip> -Algorithm SHA256` equals the `.sha256` file.
3. `dotnet list SAM.sln package --vulnerable --include-transitive` reports nothing.
4. The strict analyzer pass (`TESTING.md`) has no finding since the last release that the changes cannot explain.
5. `gitleaks git . --redact` (if installed; `gitleaks detect` before version 8.19) finds no secret in the history
   about to be pushed.
6. CI has passed on the exact commit that will be tagged:
   `gh run list --workflow ci.yml --commit <sha>`. Nothing is tagged or published while it is red or running.

## Publish
Either run `pwsh ./release.ps1` without the switch on `master` (it checks the remote, the git identity, the
GitHub CLI account and that the tag is free, asks for `RELEASE <v>`, then makes one release commit and pushes
it, waits for CI to pass on that commit, and only then tags it and creates the GitHub release; it requires the
owner's GitHub no-reply address as the commit email, refuses to commit untracked screenshots, key or environment
files and local tool settings, and checks the archive and its checksum again just before uploading), or do the
same steps by hand when the work should land as several commits through a pull request:
1. Branch `release/<v>` from `master`; commit in logical steps as `k0ishiii` (repo-local identity, no AI
   co-author trailers); include the new archive and checksum.
2. Push the branch and open a pull request into `master`; wait for CI to pass on the branch's last commit,
   which is the commit `master` moves to and the tag names.
3. Fast-forward `master` to the branch and push it; never force-push.
4. `git tag -a v<v> -m "Steam Achievement Manager v<v>"` on that commit; push the tag.
5. `gh release create v<v> <zip> <zip.sha256> --title "Steam Achievement Manager v<v>" --notes-file .release-work/release-notes.md --verify-tag --latest`.

If CI fails after the script has pushed its release commit, the script stops before the tag: the commit stays
on `master`, untagged. Fix forward with new commits, wait for CI, then tag and publish by hand (steps 4 and 5).

## After publishing
- Download both assets from the release into a new empty folder, check the hash again, extract, start both
  executables.
- Check that the commits and the tag are authored by `k0ishiii` and that the collaborators did not change.
- Update `docs/engineering/PROJECT_STATUS.md`.

## Rollback
A bad release is replaced, not rewritten: mark the GitHub release as a pre-release or delete it (owner's
decision), fix forward and release the next patch version. Never move or delete a pushed tag.
