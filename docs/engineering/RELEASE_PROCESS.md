# Release process

How a SAM release is versioned, built, verified and published. Publishing needs the owner's go-ahead for that
release.

## Version
Semantic versioning. One version, named in:
- `Directory.Build.props`: `Version`, and `AssemblyVersion` / `FileVersion` with a fourth part `.0`;
- `release.ps1`: `$Version`;
- `CHANGELOG.md`: the newest section `## [x.y.z] - yyyy-mm-dd`, its compare link and the `[Unreleased]` link,
  and the section's `### Highlights` list (see *Release notes*);
- `README.md`: the archive name, in the download step and the checksum example.

`ReleaseMetadataTests` (category Release) fails when any of these disagree. Also update by hand: `SECURITY.md`
when a new major or minor line becomes the supported one.

## Package
```powershell
pwsh ./release.ps1 -PackageOnly
```
Builds Debug and Release for x86, runs the tests (SteamReal left out by name), publishes both shells for
`win-x86` (framework-dependent, precompiled with ReadyToRun: DECISIONS 23), merges them into one flat folder and verifies it: the file list, the version
stamped on every assembly, x86 images, runtime configuration, shared assemblies identical between the two shells,
and that no file names the build folder or the user profile. It writes:
- `release-assets/SteamAchievementManager-<v>-win-x86.zip` and `.zip.sha256` (sha256sum format, LF);
- `.release-work/release-notes.md`, the release notes (ignored by git).

It deletes other versions' archives from `release-assets/`, which git ignores: archives are published only as
GitHub release assets, never committed. `-PackageOnly` makes no tag, push or release.

## Release notes
Every GitHub release, back to 7.0.0, has the title `Steam Achievement Manager <v>` and the same short notes:
the title again, the line *A clean, lightweight Windows application for managing Steam achievements and
statistics.*, then *What's new*, *Requirements* (Windows, the .NET Desktop Runtime and its architecture, Steam)
and *Downloads* (the archive and its checksum file). *What's new* is the `### Highlights` list at the top of the
version's changelog section: one to six short items, one sentence or two each, about what a user notices. The
rest of the section stays in the changelog. `release.ps1` refuses a version without highlights before it builds.
Releases before 9.0.0 also open with a legacy notice, because they need .NET 8, and 7.0.0 to 8.2.0 end with
*Rebuilt download files*: why their files were replaced, the commit and SDK they were rebuilt from, and their
SHA-256 checksums (DECISIONS 25).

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
The version, changelog and documents reach `master` like any other change: branch `release/<v>`, commits as
`k0ishiii` (repo-local identity, no AI co-author trailers), a pull request, CI passing on its last commit, then
`master` fast-forwarded to that commit and pushed, never force-pushed. Publishing commits nothing. On `master`,
with a clean working tree:
```powershell
pwsh ./release.ps1
```
It checks the remote, the git identity (the owner's GitHub no-reply address, no AI identity), the GitHub CLI
account, that `HEAD` is `origin/master` and that CI passed on that exact commit, and that neither the tag nor the
release exists. It then builds, tests and verifies the package, asks for `RELEASE <v>`, creates the annotated tag
on that commit, pushes it, checks the archive and its checksum once more, and creates the GitHub release with
both files and the notes, marked Latest. By hand, the last two steps are:
1. `git tag -a v<v> -m "Steam Achievement Manager v<v>" <commit>`, then `git push origin v<v>`.
2. `gh release create v<v> <zip> <zip.sha256> --title "Steam Achievement Manager <v>" --notes-file .release-work/release-notes.md --verify-tag --latest`.

## After publishing
- Download both assets from the release into a new empty folder, check the hash again, extract, start both
  executables.
- Check that the commits and the tag are authored by `k0ishiii` and that the collaborators did not change.
- Update `docs/engineering/PROJECT_STATUS.md`.

## Rollback
A bad release is replaced, not rewritten: mark the GitHub release as a pre-release or delete it (owner's
decision), fix forward and release the next patch version. Never move or delete a pushed tag.
