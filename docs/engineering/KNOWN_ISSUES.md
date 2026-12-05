# Known issues

Only open items. Each has a severity (P0 critical to P4 informational) and what would close it.

| ID | Severity | Issue | To close it |
|---|---|---|---|
| KI-3 | P4 | Callbacks are marshalled without checking `CallbackMessage.ParamSize` against the struct size | skip or report a short payload |
| KI-6 | P4 | Not seen on screen at 150 % display scaling (checking it means changing a display setting). Layout is in device-independent units, and `ToolbarLayoutTests` checks every toolbar from each window's minimum width to beyond its default | look at both windows once at 150 % |
| KI-7 | P4 | Steam sends a game's `UserStatsStored` to every connection on it, and they share one local copy of its values. If the game itself or another tool stores while SAM waits for its verdict, SAM takes that verdict as its own; its values were committed by that store too, unless the other program changed the same item in between | none in Steam's API; advise closing the game while using SAM |

Resolved in 8.3.0: KI-1 (the reset's own verdict is booked like an abandoned store's), KI-2 (an account switch
while connected is treated as a disconnect before any store), KI-4 (BinaryFormatter off; plain-text copy and paste
checked by hand), KI-5 (measured, not a problem: re-filtering and re-sorting a 20,000-game library takes about
6 ms per search change, `PickerSearchPerformanceTests`), and the minimum-window-size part of KI-6 (toolbars wrap
instead of clipping).

Archives published before 8.3.0 name the folder they were built in, under the builder's user profile, inside each
assembly. Fixed for 8.3.0 and later (DECISIONS 17); the earlier archives are unchanged.
