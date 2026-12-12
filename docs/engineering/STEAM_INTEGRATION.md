# Steam integration

How SAM talks to Steam, what has been verified about it, the rules for changing that code, and the record of
every real-Steam test.

## Connection
- `SAM.API/Steam.cs` reads `HKLM\SOFTWARE\Valve\Steam\InstallPath` (must be fully qualified), loads
  `steamclient.dll` from there and resolves `CreateInterface`, `Steam_BGetCallback`, `Steam_FreeLastCallback`
  (all cdecl).
- `Client.Initialize(appId)` sets `SteamAppId`, creates `SteamClient018`, a pipe, connects to the global user, and
  obtains the interfaces below; a missing one is a `ClientInitializeException(GetInterface)`.
- The pipe belongs to the UI thread. Each shell pumps callbacks with a `DispatcherTimer` at `Input` priority every
  100 ms. `Client.CheckConnection` treats `GetConnectedUniverse() == 0` as a disconnect.

## Interfaces in use (verified 2026-11-01 against SDK headers and Proton's Windows ABI)
| Interface | SDK | Slots SAM calls |
|---|---|---|
| `SteamClient018` | 1.43-1.45 | CreateSteamPipe, BReleaseSteamPipe, ConnectToGlobalUser, ReleaseUser, GetISteamUser, GetISteamFriends, GetISteamUtils, GetISteamUserStats, GetISteamApps |
| `STEAMUSERSTATS_INTERFACE_VERSION013` | 1.61+ | GetStat (float, int32), SetStat (float, int32), GetAchievement, SetAchievement, ClearAchievement, GetAchievementAndUnlockTime, StoreStats, GetAchievementIcon, GetAchievementDisplayAttribute, RequestUserStats, ResetAllStats, RequestGlobalAchievementPercentages, GetAchievementAchievedPercent |
| `SteamUtils005` | 1.10+ | GetConnectedUniverse, GetIPCountry, GetImageSize, GetImageRGBA, GetAppID |
| `SteamUser012` | 1.04+ | BLoggedOn, GetSteamID (hidden return buffer) |
| `SteamFriends017` | up to 1.61 | GetPersonaName (slot 0), GetMediumFriendAvatar (slot 35); optional, verified 2026-12-05 against SDK 1.61 and Proton 10.0 |
| `STEAMAPPS_INTERFACE_VERSION008` | 1.37+ | BIsSubscribedApp, GetCurrentGameLanguage |
| `STEAMAPPS_INTERFACE_VERSION001` | 1.00 | GetAppData |

Callbacks: `AppDataChanged` 1001 (only the app id is read), `UserStatsReceived` 1101 (24 bytes; steam id at
offset 12 because `CSteamID` is packed to 1), `UserStatsStored` 1102, `PersonaStateChange` 304 (16 bytes; change
flags at 8, SAM reads name 0x1 and avatar 0x40), `AvatarImageLoaded` 334 (20 bytes; image, width and height at
8, 12 and 16).

## Account identity
The badge in both windows shows the account Steam is signed in to, read live from the client and nothing else
(`SteamAccountViewModel`, `SteamAccountReads`):
- The SteamID64 is the one the window opened with (`GetSteamID`). The persona name is `GetPersonaName`, cleaned
  of control characters and cut to 64 characters.
- The avatar is `GetMediumFriendAvatar(steamId)`: 0 means the account has none, -1 that Steam is still fetching it
  (`AvatarImageLoaded` follows), any other value an image read with `GetImageSize` and `GetImageRGBA` (at most
  256 x 256, RGBA turned into BGRA). An image is shown only when it belongs to the SteamID the window opened with.
- `PersonaStateChange` for that account re-reads the name or the avatar. Nothing is read from Steam's files,
  nothing is downloaded, and the one avatar is held in memory only.
- Every 10th pump (once a second) the window re-reads `GetSteamID`. A different answer has to come twice in a
  row: 0 shows "Not signed in" until the same account is back; another account takes the window offline for
  good, because everything on screen belongs to the first one. A disconnect clears the badge too.
- Without `SteamFriends017` the badge shows the SteamID64 and a plain glyph; the rest of SAM is unaffected.

## Store and verdict pipeline
`SetAchievement` and `SetStat` only change Steam's local copy; `StoreStats` commits everything set since the last
store, and Steam answers later with `UserStatsStored` (result 1 = OK, 8 = invalid parameter: Steam has reverted
and resent its values). Steam attaches no operation id, only the app id, so SAM serialises stores and counts
outstanding verdicts. The invariants are listed under "Changing this code"; the tests that pin them live in
`AchievementManagerIntegrityTests` and `AchievementManagerViewModelTests`.

Each changed achievement shows where its change stands (`AchievementViewModel.ChangeState`): *NOT STORED* while
it is only staged; *STORING…* from `StoreStats` until the verdict; nothing once Steam confirms exactly what was
sent; *STORE FAILED* when Steam's verdict is not OK, until the user stores again, edits it or reloads values that
match; *UNCONFIRMED* when the store is abandoned (no verdict within 30 s, a disconnect or shutdown), until the
next load shows what Steam holds. If `StoreStats` itself fails, nothing was sent: the staged values are rolled
back and the edits discarded, as before. Editing an achievement clears its last outcome, except while it is
being stored. `AchievementChangeStateTests` pins every transition.

`ResetAllStats` also stores and gets a verdict of its own; `ResetAllAsync` books that verdict like an abandoned
store's, so it cannot settle a later store. Verified on Spacewar: exactly one verdict (result 1) for every kind of
reset, statistics only or with achievements, with something to reset or nothing.

## Several connections to one game
Verified on Spacewar (ledger below):
- Steam sends `UserStatsStored` to **every** connection open on the game, not only to the one that called
  `StoreStats`.
- All connections on a game share **one local copy** of its values: a change set but not stored on one is read
  on another, and a store from any of them commits it.

So a second SAM window on the same game could take the other window's verdict for its own store. SAM allows one
manager window per game (`SAM.Game/GameInstanceGuard.cs`): a second start brings the open window forward. The
game itself, or another tool, storing while SAM waits for a verdict is still indistinguishable (KI-7 in
`KNOWN_ISSUES.md`).

## Changing this code
Native interop (`SAM.API`):
- Every vtable slot, delegate signature and callback struct must match the Windows ABI. Check a change against
  the Steamworks SDK header for that interface version (mirror: github.com/rlabrecque/SteamworksSDK) and
  Proton's `lsteamclient` Windows layout, cite the source in a code comment, and add a layout test to
  `SteamInteropTests`.
- Calls are x86 `thiscall`: the object pointer is the delegate's first parameter. C++ overloads appear in the
  MSVC vtable in reverse declaration order (the float `GetStat`/`SetStat` before the int32 ones).
- Callback structs are packed to 8, but `CSteamID` and `CGameID` are packed to 1: a steam id after an `int` sits
  at offset 12, not 16. Every `bool` crossing the boundary is marshalled as `I1`.
- Strings Steam returns are borrowed: copy them at once, never free them. Buffers passed to Steam are bounded.

Store pipeline (`AchievementManagerViewModel`):
1. A store accepts only what it sent (`Store`/`AcceptStored` on the achievement and statistic view models); an
   edit made while a verdict is pending stays pending.
2. At most one store waits for a verdict. A gradual store waits for each item's verdict before the next, and
   skips items the user put back or that became protected.
3. A store that times out (30 s) is abandoned; its late verdict is dropped for 2 minutes, so it cannot settle a
   later store.
4. `UserStatsReceived` deliveries that arrive while a store is pending are deferred until its verdict.
5. Disconnect and shutdown abandon the pending store, record the new state, and cancel a gradual store last
   (cancelling can resume it inline).
6. Every change here gets a fake-based regression test (`FakeStats`, `AutoConfirmStore = false` to hold
   verdicts), checked by restoring the old behaviour and watching the test fail.

Real-Steam tests write to the signed-in account, so they are run deliberately, never by CI (`TESTING.md`):
- Spacewar (480), Valve's test app, unless the owner names another game. Never a ranked, competitive or
  multiplayer game, never several games or the whole library in one operation.
- Before any write, read the values through a fresh load and record them in the ledger below.
- Allowed writes: unlock a locked achievement and lock it again; change a statistic that is neither
  increment-only nor protected or server-set, then restore it. Check each write and each restoration with a
  fresh load, not the screen state.
- Never on a real game: reset all stats, increment-only statistics, protected or server-set statistics.
- An unexpected result stops all writing until it is understood.

## Real Steam test ledger
Every real write, in order. "Fresh read" means values read back through a new load, not the screen state.

| Date | App (id) | Operation | Before | Requested | Verdict | Fresh read after | Restored and verified |
|---|---|---|---|---|---|---|---|
| 2026-12-04 | Spacewar (480) | read only: all values | 5 achievements locked; 6 statistics at 0, all increment-only | - | - | `UserStatsReceived` account id at offset 12 = signed-in account | - |
| 2026-12-04 | Spacewar (480) | unlock `ACH_WIN_ONE_GAME` | locked | unlocked | 1 | unlocked (15:20:23Z) | locked again, verdict 1, fresh read locked |
| 2026-12-04 | Spacewar (480) | `NumGames` 0 → 1 | 0 | 1 | 1 | 1 | yes, by the reset below |
| 2026-12-04 | Spacewar (480) | `NumGames` 1 → 0 (increment-only) | 1 | 0 | none: `SetStat` returned false | 1 | - |
| 2026-12-04 | Spacewar (480) | `ResetAllStats(false)` | `NumGames` 1, others 0 | stats to defaults | 1 (a verdict of its own) | all 6 statistics 0; achievements still locked | state equals the 'before' row |
| 2026-12-04 | Spacewar (480) | SAM UI: tick "Winner" (`ACH_WIN_ONE_GAME`), Store changes | locked (fresh load) | unlocked | 1; banner "Stored 1 achievements and 0 statistics." (wording since fixed) | Reload: unlocked (18:25 local) | unticked and stored through the UI, verdict 1; Reload: 0 of 5 unlocked |
| 2026-12-04 | Spacewar (480) | two connections: unlock `ACH_WIN_ONE_GAME` and store on the first | locked | unlocked | 1, and the second connection was sent the same verdict | - | locked again on the first, verdict 1 (also sent to the second); fresh read locked |
| 2026-12-04 | Spacewar (480) | two connections: `SetAchievement` unlocked on the first, no store | locked | not stored | - | the second connection reads it unlocked | put back without a store; the first reads locked |
| 2026-12-04 | Spacewar (480) | read only: final check from a new process | - | - | - | 5 achievements locked; 6 statistics 0 | equals the first row |
| 2026-12-04 | Spacewar (480) | `ResetAllStats(false)`, nothing to reset (test `HowManyVerdictsEachKindOfResetIsAnsweredWith`) | 5 locked; 6 statistics 0 (fresh read) | stats to defaults | exactly 1 in 10 s, result 1 | - | nothing changed |
| 2026-12-04 | Spacewar (480) | `ResetAllStats(true)`, nothing to reset | same | stats and achievements to defaults | exactly 1 in 10 s, result 1 | - | nothing changed |
| 2026-12-04 | Spacewar (480) | unlock `ACH_WIN_ONE_GAME`, then `ResetAllStats(true)` | locked | unlocked, then reset | unlock 1; reset exactly 1 in 10 s, result 1 | unlocked before the reset | fresh read after the reset: 5 locked, 6 statistics 0 |
| 2026-12-06 | Spacewar (480) | read only: all values, built for .NET 10 | 5 achievements locked; 6 statistics 0 | - | - | the same | - |
| 2026-12-06 | Spacewar (480) | read only: the account badge (test `TheBadgeShowsTheSignedInAccountsOwnNameAndAvatar`, then both windows on screen) | - | - | - | state Ready, persona name present, 64 x 64 avatar of the signed-in account; read through SAM's own code it is the picture Steam shows on the account's profile page, and both windows show it with Steam's name | - |
| 2026-12-06 | Spacewar (480) | full SteamReal suite on the .NET 10 build (11:26 to 11:27 UTC), in run order. Unlock `ACH_WIN_ONE_GAME` (test `AnUnlockIsConfirmedByTheVerdictAndUndone`) | 5 locked; 6 statistics 0 | unlocked | 1 | unlocked | locked again, verdict 1, fresh read locked |
| 2026-12-06 | Spacewar (480) | two connections: `SetAchievement` unlocked on the first, no store | locked | not stored | - | - | put back without a store; fresh read locked |
| 2026-12-06 | Spacewar (480) | `NumGames` 0 → 1, then 1 → 0, then `ResetAllStats(false)` (test `SteamKeepsAnIncreaseRefusesADecreaseAndAnswersAReset`) | 0 | 1, then 0 | 1; the decrease was not kept; the reset was answered | 1 after the decrease; after the reset, 6 statistics 0 and every achievement locked | state equals the 'before' row |
| 2026-12-06 | Spacewar (480) | integer statistic change (test `AnIntegerStatisticChangeIsConfirmedByTheVerdictAndUndone`) | - | nothing: every Spacewar integer statistic is increment-only, so the test does not run | - | - | - |
| 2026-12-06 | Spacewar (480) | two connections: unlock `ACH_WIN_ONE_GAME` and store on the first, then lock and store | locked | unlocked, then locked | 1, then 1 | - | fresh read locked |
| 2026-12-06 | Spacewar (480) | `ResetAllStats(false)` and `ResetAllStats(true)` with nothing to reset, then unlock `ACH_WIN_ONE_GAME` and `ResetAllStats(true)` (test `HowManyVerdictsEachKindOfResetIsAnsweredWith`) | 5 locked; 6 statistics 0 (checked by the test) | stats and achievements to defaults | unlock 1; the reset verdict counts were not kept in this run's log | unlocked before the last reset | fresh read after it: 5 locked, 6 statistics 0 |
| 2026-12-06 | Spacewar (480) | read only: final check from a new process (11:27 UTC) | - | - | - | 5 achievements locked; 6 statistics 0 | equals the first row of the day |

Findings: Steam enforces increment-only in `SetStat` itself; every reset is answered by exactly one
`UserStatsStored` of its own, with or without achievements and even with nothing to reset (why `ResetAllAsync`
books that verdict so it cannot settle a later store); verdicts are sent to every connection
on the game and all of them share one local copy of its values (see "Several connections to one game").
