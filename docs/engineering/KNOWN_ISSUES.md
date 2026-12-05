# Known issues

Only open items. Each has a severity (P0 critical to P4 informational) and what would close it.

| ID | Severity | Issue | To close it |
|---|---|---|---|
| KI-8 | P2 | SAM targets .NET 8, out of Microsoft support since 2026-11-10 (last update 8.0.34): the runtime users must install gets no more security fixes | retarget to .NET 10 LTS (supported to 2028-11-14) in a new major version, since users need a different runtime: projects, CI SDK, `release.ps1` runtime check, docs; full verification and an on-screen check |
| KI-3 | P4 | Callbacks are marshalled without checking `CallbackMessage.ParamSize` against the struct size | record the `ParamSize` real Steam sends for each callback SAM handles, then skip or report a shorter payload; guessing the sizes risks dropping valid callbacks |
| KI-6 | P4 | Not seen on screen at 150 % display scaling (checking it means changing a display setting). Layout is in device-independent units; `ToolbarLayoutTests` checks every toolbar from each window's minimum width to beyond its default, and `WindowPlacementTests` that a window larger than the work area opens inside it, as both do at 150 % on a 1080p display | look at both windows once at 150 % |
| KI-7 | P4 | Steam sends a game's `UserStatsStored` to every connection on it, and they share one local copy of its values. If the game itself or another tool stores while SAM waits for its verdict, SAM takes that verdict as its own; its values were committed by that store too, unless the other program changed the same item in between | none in Steam's API; advise closing the game while using SAM |

Resolved in 8.3.0: KI-1 (the reset's own verdict is booked like an abandoned store's), KI-2 (an account switch
while connected is treated as a disconnect before any store), KI-4 (BinaryFormatter off; plain-text copy and paste
checked by hand), KI-5 (measured, not a problem: re-filtering and re-sorting a 20,000-game library takes about
6 ms per search change, `PickerSearchPerformanceTests`), and two parts of KI-6: toolbars wrap instead of clipping
at the minimum window size, and a window larger than the work area (both, at 150 % on a 1080p display) is shrunk
to fit instead of opening with its title bar above the screen (DECISIONS 18).

Archives published before 8.3.0 name the folder they were built in, under the builder's user profile, inside each
assembly. Fixed for 8.3.0 and later (DECISIONS 17); the earlier archives are unchanged.
