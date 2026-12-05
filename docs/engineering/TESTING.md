# Testing

How SAM is tested, and what to watch for when adding tests. The checklist version is the skill
`.claude/skills/sam-testing`.

## Commands (repository root)
```powershell
dotnet build SAM.sln -c Debug -p:Platform=x86
dotnet test SAM.sln -c Debug --no-build
dotnet test SAM.sln -c Debug --no-build --filter "Category=Unit"
dotnet test SAM.sln -c Debug --no-build --filter "FullyQualifiedName~ToolbarLayoutTests"
```
- The test host is 32-bit: it needs the **x86** .NET 8 runtime as well as the SDK.
- Run tests on `SAM.sln`, not on `SAM.Tests.csproj`: only the solution maps every project to its x86 platform.
- A running SAM window locks the assemblies in `bin\`; close it before building.
- `release.ps1 -PackageOnly` builds and tests Debug and Release before it packages.

## Categories
Every test class carries `[Trait(TestCategory.Name, TestCategory.X)]` (`SAM.Tests/TestCategory.cs`).

| Category | What | In CI |
|---|---|---|
| Unit | logic in memory; fakes stand in for Steam | yes |
| Integration | file system or a local HTTP server; never Steam | yes |
| UI | real WPF windows and controls on the shared dispatcher fixture (`WpfCollection`) | yes |
| Performance | timed work far beyond real use, against a generous budget | yes |
| Release | versions, changelog and readme agree | yes |
| SteamReal | the real Steam client and the signed-in account | **never** |

## Fakes
`SAM.Tests/Fakes.cs`: `FakeStats` (achievements, statistics, verdicts; `AutoConfirmStore = false` holds a store's
verdict until the test raises it; `SimulateDisconnect()`), `FakeLibrary` (games, ownership, disconnects),
`FakeDialogService`, and `CultureScope` for locale-sensitive tests. Nothing in the suite reaches Steam or the
network.

## Real Steam tests (opt-in)
`SAM.Tests/SteamRealTests.cs`, attribute `[SteamRealFact]`: they skip unless `SAM_STEAM_REAL=1`. They need Steam
running and signed in, write to that account on Spacewar (480) and undo every write.
```powershell
$env:SAM_STEAM_REAL = '1'
dotnet test SAM.sln -c Debug --no-build --filter "Category=SteamReal" --logger "console;verbosity=detailed"
Remove-Item Env:SAM_STEAM_REAL
```
Run them only when the current request authorizes real Steam work, and record each write in the ledger in
`STEAM_INTEGRATION.md` (skill `sam-steam-integration`).

## Pitfalls in WPF tests
- Closing `SAM.Game.MainWindow` with unstored changes opens a modal prompt that blocks the shared UI thread:
  revert staged edits first.
- Showing the manager window starts a load and keeps it busy until a schema arrives: call `manager.Load(schema)`
  after `window.Show()`.
- Assert logical focus (`FocusManager.GetFocusedElement`), not keyboard focus: a test window is not in the
  foreground on a shared desktop or in CI.
- Never change `Environment.CurrentDirectory`: it is process-wide, and test classes run in parallel.
- Store verdicts resume on a pool thread in tests (no dispatcher): wait with `SpinWait.SpinUntil`. Cancelling can
  resume awaiting code inline, so set every flag that code reads before calling `Cancel()`.
- Fake images must not use real CDN URLs; the image cache would download them.
- XML, XAML and props comments must not contain two hyphens in a row: MSBuild and `release.ps1` fail to parse
  them.

## Proving a test catches its bug
There is no mutation tool for this x86 WPF solution (Stryker.NET was evaluated and not adopted). For every fix:
1. Copy the production file to a scratch folder.
2. Put the old behaviour back (`[IO.File]::WriteAllText` with the mutant), build, run the new tests: they must fail.
3. Restore the copy **and touch it** (`(Get-Item $file).LastWriteTime = Get-Date`). `Copy-Item` keeps the old
   timestamp, so the incremental build skips the project and `bin\` keeps the mutant.
4. Build and run again: they must pass.

Tests that read repository files at run time (`ReleaseMetadataTests`) need no rebuild between steps.

## Checking on screen
Automated UI tests cover layout, bindings, names and focus, but a change to what the user sees is also checked in
the running app: Picker and manager at their minimum (640 and 720 pixels wide) and default sizes, both tabs.
Screenshots of the real app show the signed-in SteamID64: keep them out of the repository.
