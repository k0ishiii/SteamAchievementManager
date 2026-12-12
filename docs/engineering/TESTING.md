# Testing

How SAM is tested, and what to watch for when adding tests.

## Commands (repository root)
```powershell
dotnet build SAM.sln -c Debug -p:Platform=x86
dotnet test SAM.sln -c Debug --no-build
dotnet test SAM.sln -c Debug --no-build --filter "Category=Unit"
dotnet test SAM.sln -c Debug --no-build --filter "FullyQualifiedName~ToolbarLayoutTests"
```
- The test host is 32-bit: it needs the **x86** .NET 10 runtime as well as the SDK. CI installs the x86 SDK
  itself and fails early unless `dotnet --info` reports `win-x86` (DECISIONS 19).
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
verdict until the test raises it; `SimulateDisconnect()`), `FakeLibrary` (games, ownership, disconnects); both derive from `FakeSteamAccount` (the signed-in account, persona
name, avatar reads and the account callbacks),
`FakeDialogService`, and `CultureScope` for locale-sensitive tests. Nothing in the suite reaches Steam or the
network, or changes anything in the user's SAM folder.

## Cache and settings folders
`SAM.Tests/TestCacheRoot.cs` runs before any test and points every cache at a folder of the run's own,
`%TEMP%\SAM.Tests\Cache-<process>-<id>`, and SAM's settings (the list of hidden games) at its `Settings`
subfolder; the folder is removed when the test process exits, and a folder left by a killed run is removed by a
run a day later. No test writes, deletes or prunes anything in `%AppData%\SAM`: its listing (every file and
folder, with sizes and times) is the same after a full run. A SAM running at the same time changes that folder
too, so close SAM while the tests run; `CacheIsolationTests` then says what changed (which of SAM's folders, file
or folder, size and time), never a name. A watcher on the folder recorded no change at all during three full runs
(9.1.0). `CacheIsolationTests` checks the redirect, compares that listing before and after using every kind of
cache, and checks how the application chooses its own folder. It reads each size and time from the entry itself:
a folder's listing holds copies that NTFS brings up to date only once something opens the entry, so after SAM had
written its cache the walk before the test could read an old time and the walk after it the true one, a change
nobody made (found and fixed after 9.1.0).
A test that needs a cache of its own uses `TemporaryCacheCategory`, which removes its folder when disposed.

## Real Steam tests (opt-in)
`SAM.Tests/SteamRealTests.cs`, attribute `[SteamRealFact]`: they skip unless `SAM_STEAM_REAL=1`. They need Steam
running and signed in, write to that account on Spacewar (480) and undo every write.
```powershell
$env:SAM_STEAM_REAL = '1'
dotnet test SAM.sln -c Debug --no-build --filter "Category=SteamReal" --logger "console;verbosity=detailed"
Remove-Item Env:SAM_STEAM_REAL
```
Run them deliberately, following the rules in `STEAM_INTEGRATION.md` ("Changing this code"), and record each
write in its ledger.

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
- A busy CI runner can stall a test for seconds (more than 2.9 s has been seen). Wait for the event under test,
  with `SpinWait.SpinUntil` on the state it produces, rather than a fixed delay. Where only time itself can be
  tested, leave at least 2.5 s of slack and assert that the timing premise held, so a stall fails clearly instead
  of passing or failing for the wrong reason. When a stall leaves a run inconclusive rather than wrong, record
  what the premise needs and repeat only a run in which it failed, three runs at most; a run in which it held
  gives the verdict at once (`HttpDownloaderTests.ASlowButSteadyBodyIsNotMistakenForAStalledOne` notes when each
  part was sent).
- A class that times real waits (deadlines, stalls, delayed cancellations) joins
  `[Collection(TimingCollection.Name)]`, which xUnit runs alone after every other collection. Tests running in
  parallel can delay its threads for seconds: `HttpDownloaderTests` failed twice in CI while the run as a whole
  never paused for more than 2.6 s.
- `ThemedWindow` shrinks and re-centres a `CenterScreen` window that does not fit the work area (DECISIONS 18).
  Windows a test parks off screen (`WindowStartupLocation.Manual`, `Left`/`Top` at -32000) are left alone.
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

For 9.1.0 a script did this for 18 safeguards at once (hidden list saved, a damaged or locked list never
written over, each change state, known games first, the early requests and pump, the Delete key and the card
menu): each mutant failed at least one test, and every file was restored byte for byte, checked against SHA-256
hashes taken before the run.

## Strict analyzer pass
The normal build runs .NET's default analyzers and has no warnings. Before a release, and after a change to native
calls, disposal or networking, also run every rule:

```powershell
dotnet build SAM.sln -c Debug -p:Platform=x86 -p:AnalysisMode=All -p:GenerateDocumentationFile=true -p:EnforceCodeStyleInBuild=true -p:NoWarn=CS1591 -t:Rebuild -nologo > analyzers.log
```

Compare the log with one built from the commit before the change, by file, rule and message rather than by line
number: a change should add nothing it cannot explain. At 9.0.0 the pass reports 601 warnings and no errors (551
at the move to .NET 10, whose analyzers add CA1515 and CA2263 to the 536 of .NET 8), all reviewed:
- Design and style rules the code does not follow on purpose: delegate-typed events, visible fields in the Steam
  wrapper, schema and key-value types, equality members on interop structs and small result types such as
  `AvatarRead`, catch-all handlers where a failure must be reported or survived rather than end the program
  (callback pump, start-up, crash guard, commands, cache, file and image work, the account badge's reads),
  public types in the shells that could be internal (CA1515; the tests use most of them), naming, and
  suggested rewrites such as `ThrowIfNull` and generic overloads (CA2263).
- False positives: CA1508 in `Client` (`CreateInterface` returns null when Steam lacks the interface); CA2000 on
  the game guard's mutex and the downloader's handler, which their owners dispose; CA2213 and CA1001 on
  `CancellationTokenSource` and `SemaphoreSlim` fields that are cancelled but not disposed, so that work still
  running can finish against them (neither creates a wait handle or a timer).
- Choices: CA1305, unlock times shown in the user's own date format; CA5399, certificate revocation not checked
  online, the .NET default: SAM downloads a public game list and public artwork, and a check would add requests
  to the certificate authorities and one more way for downloads to fail.
- In the tests, mostly CA2000 (objects a test lets go), CA1307 (string comparisons without a
  `StringComparison`) and CA5394 (`Random` builds test documents, never anything secret); none of it ships.

At 9.1.0 the pass reports 706 warnings and no errors, against 602 on the commit before it. By file, rule and
message it adds 28 and removes none, all of the kinds above: in the new code delegate-typed events, explicit
`ArgumentNullException` throws, a public dialog class, `IndexOf(char)` (ordinal anyway), a `SemaphoreSlim`
that is never disposed, and a catch-all that turns a loader's synchronous throw into a failed task, which the
picker reports like any other failure; the other 20 are in the new tests.

CA5392 stays at zero: every P/Invoke loads its DLL from System32 only, and `NativeImportTests` checks it.

## Measuring start-up
A change made for speed or memory is measured before and after, never estimated; the 9.0.0 figures are in
`DECISIONS.md` (23) and `CHANGELOG.md`. The method, so that later measurements compare:
- Measure the packages users get (`release.ps1 -PackageOnly`), each extracted into a folder of its own, with Steam
  running and signed in and nothing heavy running beside them. The game window opens Spacewar (480), read only.
- A startup hook (`DOTNET_STARTUP_HOOKS`; a measuring tool, never part of SAM) counts from the moment the process
  was started. It watches the shell's `Status` to time each load phase and the ready list, and records managed
  allocations, collections, JIT, CPU and memory when the list is ready and three seconds later.
- From outside, a driver records when the main window appears and keeps sending it `WM_NULL`, timing how long the
  UI thread takes to answer; no answer may take 50 ms. It then closes the window as a user would and times the
  exit.
- The builds being compared alternate start by start, 10 to 12 starts each after one warm-up start. Steam's own
  answers vary by tens of milliseconds from one session to the next, so only builds measured in the same series
  are compared. Report the median, the 90th percentile and the worst start.

## Checking on screen
Automated UI tests cover layout, bindings, names and focus, but a change to what the user sees is also checked in
the running app: Picker and manager at their minimum (640 and 720 pixels wide) and default sizes, both tabs.
Screenshots of the real app show the signed-in SteamID64: keep them out of the repository.
