# The :4219 game-state stream reports only changed states, in Battlelog's tab-delimited grammar

Status: Accepted

## Context
Battlelog follows a launched game through `:4219`. The games publish their state on a "snowroller" named
pipe; the facts EA publishes nowhere are each game's `:4219` tag and pipe name, keyed by EA master title id:

| Master title id | Game | Tag | Pipe |
|---|---|---|---|
| 50182 | Battlefield 3 | `VENICE` | `venice_snowroller` |
| 76889 | Battlefield 4 | `WARSAW` | `warsaw_snowroller` |
| 182288 | Battlefield Hardline | `OMAHA-MAINLINE` | `omaha_snowroller` |

Everything else about a game (ids, exe, install) comes from EA's catalog at runtime.

Facts about the stream (as EA's own client serves it and Battlelog's reader expects):
- No state yet: HTTP 502 with body `null`. Running with a state: `{TAG}-GAME\t{state}`. Gone:
  `{TAG}-GAME\tStateChanged\tGAMEISGONE`.
- The pipe sends `KEY : VALUE` where the value carries space-separated sub-fields
  (`State_Game : State_NA 1008268354892`). Battlelog's parser wants every field tab-delimited
  (`State_Game\tState_NA\t1008268354892`), with the colon dropped for the `State_*` and `ERR` value
  families; otherwise it renders the value as one blob. This grammar is only known empirically; a looser
  split was wrong (the inner space stayed).
- An alert is `Alert : ERR_<name> <source> <reason> <additional reason> <percent-encoded text>` (BF3's PunkBuster kick,
  recorded 12 Dec 2026: `0 23 -1`). It becomes `Alert\tERR_…\t0\t23\t-1\t…`. Battlelog's `handleSnowrollerEvent`
  skips a first argument that is not a number and reads source, reason and the rest after it; source 0 is a disconnect
  by the server and 23 its PunkBuster kick. Until 12 Dec 2026 Snow put an empty argument before the name. Battlelog then
  read the name as the source and the source as the reason, so every error showed as "Something went wrong (NaN 0)", or
  "(NaN 18)" for source 18, a failed join.
- The game also sends a value-less `StateChanged` heartbeat. Forwarded, it makes Battlelog's poller call
  `currentState.indexOf(...)` on undefined, throw, and, depending on its launcher state, stop polling. This
  was why the state progression intermittently vanished on a warm second join.
- Battlelog's poller re-requests immediately after a 200, so answering the same state again makes it spin.
- Battlelog runs more than one `:4219` consumer (a background poller and the quit wait); a one-shot "gone"
  is eaten by one and the other waits forever.
- For a process Snow only found (did not start), `WaitForExitAsync` can fail to fire, which would leave
  Battlelog stuck on "waiting for game to exit".
- Under Wine the pipe lives inside wineserver and cannot be read from Snow.
- Battlelog marks the player on the server as the level starts loading. It does not track the campaign or
  co-op.

## Decision
- Real states (`StateChanged : State_X ...`), alerts and `GAMEISGONE` are forwarded; the bare
  `StateChanged` heartbeat is dropped.
- A state is answered only when it changed since the last poll (else 502 `null`); `GAMEISGONE` is reported
  on every poll until the next launch. A new launch resets the last state.
- An alert waits up to 2 minutes for Battlelog to ask, ahead of newer states and `GAMEISGONE`, and is then answered for
  5 s. The game can close right after a kick, and Battlelog waits 2 s after every 502, or up to a minute when the
  browser slows down a tab in the background. It then asked only once the game was gone and removed its bar without an
  error. Once it has the error, its bar stays when `GAMEISGONE` follows.
- Whether the game runs is a live process-list check, not the watcher's exit callback.
- Each `StartTracking` bumps a generation number so a tracker from an earlier launch cannot write back.
- Under Wine, states are synthesized in the pipe's own words from what Snow sees: the game's process
  (`State_NotLoggedIn`, then `State_Connecting`) and the player appearing on the server
  (`State_GameLoading`, then `State_Game`), so the page steps through them as with the EA app. 0116 drives them
  from the game's LSX connection and presence, with timers only as fallback.

## Consequences
- Only games in the table stream state; adding one needs its tag and pipe name.
- The synthesized states under Wine are approximations of the real ones (see 0116).

## Where
- `src/Snow.LocalServer/Battlelog/BattlelogGames.cs` (`BattlelogGame`, `BattlelogGames`)
- `src/Snow.LocalServer/Battlelog/BattlelogGameState.cs` (`BattlelogGameState`, `TrackAsync`, `Build`, `Synthesized`)
- `src/Snow.LocalServer/Battlelog/BattlelogServer.cs` (`Handle`, `_last4219`)
