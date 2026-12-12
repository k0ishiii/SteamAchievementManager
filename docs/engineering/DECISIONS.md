# Decisions

Short records of choices that are easy to second-guess later. Newest last.

1. **x86 only.** `steamclient.dll` exposes 32-bit `thiscall` vtables; every project and the published binaries
   target x86.
2. **Framework-dependent, one flat folder.** The archive ships both shells and their shared assemblies side by
   side with the docs; users install the x86 .NET 10 Desktop Runtime (.NET 8 up to 8.3.0, DECISIONS 21). Smaller download, one copy of each assembly.
3. **Companion executables are resolved to a full path** beside the running shell (or a sibling folder from the
   8.0/8.1 layout), never through the working directory or `PATH`.
4. **Stored means confirmed.** A change is shown as stored only after Steam's `UserStatsStored` verdict for the
   store that sent it, and only the values that store sent are accepted (8.3.0).
5. **Gradual store waits per item** for Steam's verdict before sending the next (8.3.0), trading a little speed
   for truthful progress and refusals that leave the item pending.
6. **Searching hidden achievements matches their real name and description** while the card stays obscured.
   Deliberate and tested (`AchievementViewModelTests`): users look hidden achievements up by name.
7. **Repository stays private** (owner's choice). Consequence on the Free plan: no branch protection, rulesets or
   code scanning. The CodeQL workflow, which could only run on a public repository, was removed in 9.0.0; made
   public, the repository can turn on code scanning's default setup, which needs no workflow file. Superseded by
   24.
8. **Not a fork.** The repository was created standalone with gibbed's full history; the original authors'
   commits, the zlib licence and their copyright notices are kept.
9. **Commit identity** is the owner's account (`k0ishiii`, GitHub noreply address), configured per repository;
   no AI co-author trailers or collaborators.
10. **Real Steam tests** run only on request, on Spacewar (480) by default, opt-in through `SAM_STEAM_REAL=1`,
    and are recorded in the ledger in `STEAM_INTEGRATION.md`.
11. **One manager window per game** (8.3.0). Steam sends a game's verdicts to every connection on it and shares
    one local copy of its values between them, so two windows on one game could take each other's verdicts.
    A second start for the same game brings the open window forward instead: a named mutex per game in the
    logon session, and a window property to find the window by.
12. **GitHub Actions is the only CI.** The AppVeyor configuration came from the upstream project; no AppVeyor
    project builds this repository, so it was removed with its badge icon.
13. **Toolbars wrap rather than clip** (8.3.0). `SAM.UI/Controls/ToolbarPanel` draws the old one-line grid rows
    wherever they fit, and moves whole groups to further lines in a narrower window. The minimum window sizes
    stay at 640 and 720 pixels, so SAM still fits small screens and high display scaling.
14. **Test categories** (`SAM.Tests/TestCategory.cs`): Unit, Integration, UI, Performance, Release and SteamReal.
    CI runs everything except SteamReal; SteamReal also skips itself unless `SAM_STEAM_REAL=1`.
15. **No window without the game's claim** (8.3.0). If a launch cannot tell whether the game is free, because
    something other than SAM holds the claim's name, it refuses with a message instead of opening unguarded.
    A claim it may not open (one held by a SAM running as administrator) counts as held. While a launch waits
    for the other window it keeps trying the claim, so a window that closes or fails meanwhile frees the game.
16. **A given-up store's late verdict stays booked** (reviewed for 8.3.0). Verdicts carry no store id. A store
    that times out books one verdict to drop, and a store whose own wait dropped a booked one still books
    another if it times out too. Booking less would stop a run of false "not confirmed" results sooner, but if
    two answers in a row were late it would let the second one confirm the store after it, a false "Stored".
    The reset's booking is backed by evidence: on Spacewar every kind of reset, statistics only or with
    achievements, with or without anything to reset, got exactly one verdict.
17. **Release binaries carry no local paths** (8.3.0). Release builds map the repository folder to `/_/`
    (`PathMap` in `Directory.Build.props`); `release.ps1` refuses a package with the build folder or the user
    profile in any file, as 8-bit or UTF-16 text. Before this every shipped assembly named the folder it was
    built in, under the builder's user profile.
18. **A centred window that does not fit is shrunk, not left to Windows** (8.3.0). WPF centres a `CenterScreen`
    window on the work area of the monitor under the mouse without checking its size, so on a small or highly
    scaled display the title bar opened above the screen. `ThemedWindow` shrinks such a window to the work area,
    never below its minimum size, and centres it again, before it is first shown. Windows placed by hand or
    sized to content are left alone: the tests park windows off screen on purpose.
19. **CI builds and tests on the x86 SDK** (8.3.0). The test host loads both shells, so it must be 32-bit. The
    job installs only the x86 .NET SDK, first on `PATH`, and fails when `dotnet --info` does not report
    `win-x86`, rather than relying on an x86 runtime the runner image happens to carry.
20. **Actions limited to GitHub-owned actions; SHA pinning not enforced by policy** (2026-12-05). The workflows
    use only `actions/*`, each pinned to a commit. Requiring SHA pinning in the repository's Actions policy
    could stop Dependabot's own update job, which runs `github/dependabot-action@main`, a branch rather than a
    commit; GitHub does not document whether that job is exempt. To undo the limit:
    `gh api -X PUT repos/k0ishiii/SteamAchievementManager/actions/permissions -F enabled=true -f allowed_actions=all`.
21. **.NET 10 LTS after 8.3.0.** .NET 8 went out of support on 2026-11-10, and 8.3.0 still needed it. The shells
    move to `net10.0-windows`, still x86 and framework-dependent, so users install the .NET 10 Desktop Runtime
    (x86), supported to 2028-11-14. C# stays at 12, so the move changes the runtime and nothing else. The
    release that ships it is a new major version: it needs a different runtime.
22. **The account badge reads the account from the running Steam client** (9.0.0). The persona name is
    `ISteamFriends::GetPersonaName`, the avatar `GetMediumFriendAvatar` and `ISteamUtils::GetImageRGBA`, for the
    SteamID the window opened with. 8.3.0 read `loginusers.vdf` and Steam's avatar cache and fell back to
    Steam's content servers: files and a server that can lag behind the client, kept for every account that
    ever signed in on the machine. Now no file is opened and nothing is downloaded for the account, and one
    image of at most 256 x 256 is held in memory. Interface `SteamFriends017` (SDK 1.61) is optional: without
    it the badge shows the SteamID64. The signed-in account is re-read every second, and a change seen twice
    in a row takes both windows offline, since every value on screen belongs to the first account.
23. **The release package is precompiled, and tiered PGO is off** (9.0.0). `release.ps1` publishes both shells
    with ReadyToRun, so a start no longer JIT-compiles SAM's own code first. Measured over 10 starts each,
    alternating with the same build without it: the picker spent 544 ms compiling before its list was ready
    instead of 743, and 1.99 s of CPU instead of 2.19; the game's list was ready 45 ms sooner. Tiered PGO
    (`<TieredPGO>false</TieredPGO>` in both shells) instruments the busiest methods and compiles them a second
    time, which pays off in processes that run for hours. In the three seconds after the picker's list
    appeared it cost 0.55 s of CPU (2.86 against 2.31 s) and 7 MB of working set (121.8 against 114.8 MB),
    and the list appeared no sooner with it: the median difference between paired starts was 10 ms. Neither
    setting changes what SAM does. Only the published package is precompiled, not the builds the tests use.
24. **Public repository, rewritten history** (2026-12-09, owner's choice; replaces 7). Before the repository went
    public its history was rewritten: the release archives and binaries that commits had added were removed, and
    personal information in files and commit messages was replaced (the folder releases were built in, under the
    builder's user profile, and an earlier account name, now `k0ishiii`). The 73 commits before the first such
    change, the upstream history among them, are the original commits with their original hashes and
    signatures; the rest keep their authors, dates and messages under new hashes. The private repository, whose
    pull request references still held the old commits, was deleted, and a new one was created from the
    rewritten history with `master` and the release tags. 27 replaced that history on 2026-12-10.
25. **Historical release files rebuilt** (2026-12-09). Every assembly in the 7.0.0 to 8.2.0 downloads named the
    folder it was built in. Each release was rebuilt in a neutral folder from the commit it had been built from,
    found from the source hashes in its PDBs (8.2.0, shipped without PDBs: its tag, confirmed by identical IL).
    7.x used the .NET 10 SDK, whose compiler emits the same IL as the original one; 8.x used the .NET 8 SDK
    8.0.428, which has the compiler they were built with, because the .NET 10 compiler emits three methods
    differently. Where the newer SDK writes `runtimeconfig.json` differently (7.0.0 to 7.2.3: it leaves out the
    BinaryFormatter switch) the original file was kept, so no release changed its runtime requirements. Each file
    was compared with the original: IL, metadata, resources, version information and runtime settings are
    identical; build paths, the commit stamp, tool version stamps and the launcher (.NET 8.0.34's unmodified
    `apphost`) differ. Both programs of every original and rebuilt release were started against Steam and opened
    Spacewar alike. Releases before 9.0.0 need .NET 8 and are marked as legacy in their notes.
26. **Releases start at 8.0.0** (2026-12-10, owner's choice). The GitHub releases, download files and tags of
    7.0.0 to 7.2.4 were removed. 7.x was the first WPF version, on .NET 8 like 8.x, which supersedes it.
27. **History begins at 8.0.0** (2026-12-10, owner's choice; replaces the history of 24). The repository was
    deleted and recreated, because its history could not be replaced without a force-push and its pull request
    references kept the old commits. Its first commit holds the source of release 8.0.0 and credits the original
    project, its author and its licence; the upstream history stays at `gibbed/SteamAchievementManager`. The 62
    commits after it keep their trees, authors, dates and messages under new hashes (the Dependabot commit loses
    GitHub's signature), and the five annotated tags keep their messages and dates. The releases were recreated
    with the same files, and their notes link the new commits.
28. **The picker lists the games it already knows first** (9.1.0). Checking ownership of the whole game list
    (about 98,000 entries, one Steam call each, on the UI thread because Steam's pipe belongs to it) took 1.6 to
    1.8 s of every start, and the list appeared only after it. SAM now keeps, for each account, the App IDs and
    types of the games the last complete check found, asks Steam about each of them again at start and lists
    them at once; the full check follows and adds the games bought since in one go when it ends, so the list does
    not move while the user scrolls. Only games Steam has just confirmed are listed, so a game the account no
    longer owns never shows; until the full check ends, only a game bought since the last one can be missing.
    The account's list is saved only after a full check that ran to the end while Steam was connected.
    Measured against 9.0.0, 10 alternating starts each with 132 games owned (medians; paired difference in
    brackets): the list is on screen 0.75 s after the start instead of 2.33 s (1.58 s sooner, every start), with
    the 131 games the full check ends with; the full check ends at 2.40 s instead of 2.33 s (+65 ms: the known
    games are confirmed first and the list is drawn while the check runs); the window is created 18 ms later and
    first drawn 6 ms later. Three seconds after the check, allocations are 9.9 MB against 9.6 MB, with the same
    collections (one of each generation) and working set (116 MB), and CPU 1.99 s against 2.41 s (not
    investigated further). The longest the window took to answer was 38 ms (46 ms in 9.0.0).
29. **Hidden games are a local setting** (9.1.0, tester's request). Hiding changes only what the picker shows:
    nothing in Steam or the library changes. The App IDs go to `%AppData%\SAM\Settings\hidden-games.json`, not to
    the cache, because the cache may be deleted at any time and this list is the user's own choice. JSON with a
    version, ids only. A file SAM cannot read is never written over: it is moved aside (`.unreadable`, numbered,
    never replacing an earlier one), and one that another program holds open is left alone, then read again and
    merged before the next save. Hiding is undone from the banner rather than confirmed beforehand, since it is
    reversed as easily as it is done.
30. **A changed achievement says where its change stands** (9.1.0, tester's question "What does PENDING mean?").
    The one label, PENDING, said "staged" before a store and nothing after it, so a refused or unconfirmed store
    looked like one never sent. Four states replace it: NOT STORED, STORING…, STORE FAILED and UNCONFIRMED, each
    with a tooltip saying what it means for Steam and what to do. Success shows as no badge, and only once Steam
    confirms exactly what was sent (`STEAM_INTEGRATION.md`). An unconfirmed change is not called failed, because
    Steam may have kept it; the reload that follows shows what Steam holds.
31. **The achievement window asks Steam before its window exists** (9.1.0). The statistics and the global
    percentages are requested when the manager starts loading, before the window is built; Steam's callbacks are
    run as soon as the window has a handle instead of on the timer's first tick, 100 ms later; and rarity is
    looked for at once instead of one interval after the list. Measured against 9.0.0, 10 alternating starts
    each opening Spacewar (medians; paired difference in brackets): achievements ready 0.70 s after the start
    instead of 0.98 s (−244 ms, every start), rarity 0.77 s instead of 1.50 s (−684 ms, every start; worst
    0.92 against 3.12 s). The list is now ready before the first frame, which comes 54 ms later (0.76 against
    0.72 s) and already shows it; the window is created 13 ms later. Allocations are unchanged (5 MB); CPU three
    seconds after the list is 0.95 s against 1.30 s, and working set 106 against 108 MB.
