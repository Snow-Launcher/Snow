# Under Wine, Battlelog's game states follow the game's own LSX connection and presence, with timers only as fallback

Status: Accepted, narrowed by 0119 (the real pipe states now win; these signals only fill the gap before the relay connects)

## Context
Under Wine the snowroller pipe cannot be read (0020), so Snow makes up the `:4219` states (0047). They used to follow
timers: "Logging in" for 4 s after the process appeared, then "Connecting" until Battlelog's `playingMp` showed the
player on a server (polled every 4 s), then "Loading level" for 12 s, then "Playing". Campaign and co-op moved on after
15 s and 30 s. So the launch bar was often early or late, and it never went back once the player left a server.

The game's real states, from the snowroller state machine: Starting, NotLoggedIn, Ready, then ClaimReservation,
Connecting, GameLoading, Game, GameLeaving and back to Ready. The message is `state target onlineId [level]`; the
online id is 0 until login. Battlelog shows Starting as "Starting...", NotLoggedIn as "Logging in...", Connecting as
"Connecting...", GameLoading as "Loading level...", Game as "Playing!" and GameLeaving as "Leaving level...". It
ignores Ready.

Real signals Snow already gets from the game:
- The game connects to Snow's LSX server (Origin SDK handshake) early in its start, and keeps the connection until it
  exits.
- The game sends `SetPresence` once it is online. BF4, captured on 2026-11-27, sent an empty rich presence first,
  then "In the menus" and "On Test Range". On a server it sent "Multiplayer: Conquest on GUILIN PEAKS as Soldier"
  (`Presence="JOINABLE"`), apparently only around the deploy screen. An empty rich presence with `JOINABLE` also
  appeared, but it is not clear whether that came at start or on the server, so `JOINABLE` alone is not used.
  No BF3 or BFH presence has been captured yet.
- Battlelog's `playingMp` marks the player on a server as the level starts to load (0047).

## Decision
`WineGameStates.Step` turns the signals into a state; `BattlelogGameState` records them:

| Signal | State |
|---|---|
| Process seen, no LSX connection yet | `State_Starting` |
| Game finished the LSX handshake | `State_NotLoggedIn` |
| First `SetPresence` (the game is online), multiplayer | `State_Connecting` |
| First `SetPresence`, campaign or co-op | `State_GameLoading` |
| Battlelog `playingMp` (or bflist) finds the player on a server | `State_GameLoading` |
| Rich presence that is not empty and has no "menu" word in it | `State_Game` |
| Rich presence with a "menu" word after being in a level | `State_GameLeaving`, then `State_Ready` after 3 s |
| Last LSX connection closed | all signals cleared (game exiting or restarting) |
| Process gone | `GAMEISGONE` (unchanged) |

- "Menu" is matched as `menu`, `menü`, `menú` or `меню` in any case, because the rich presence follows the game's
  language.
- Fallbacks keep the old timers when a signal never comes: the handshake counts as 4 s after start, login as 10 s
  after the handshake, and on a server "Playing" comes 12 s after `playingMp` for a game that never sent a
  presence, or 60 s after for one that did. Campaign and co-op move on 20 s after login.
- A new `StartTracking` keeps the login while the game's LSX connection is open (a relaunch onto the running game)
  and forgets the server and level.
- With `-v`, `[4219]` lines name each signal and each state change.

## Consequences
- The bar should match what the game does, but the mapping rests on BF4 alone. BF3 and BFH may need their presence
  texts checked.
- "Playing!" comes when the game reports a level, which in BF4 may be at the deploy screen rather than when loading
  ends.
- Any LSX client counts, so another Origin SDK game connecting at the same time would confuse the states.
- Leaving a server is seen only through the presence; Battlelog's `playingMp` is not polled again after the join.

## Where
- `src/Snow.LocalServer/Battlelog/WineGameStates.cs` (`WineGameStates.Step`, `Classify`, `WineGameSignals`)
- `src/Snow.LocalServer/Battlelog/BattlelogGameState.cs` (`ReportGameConnected`, `ReportGameDisconnected`, `ReportGamePresence`, `ReportOnServer`, `Synthesized`)
- `src/Snow.LocalServer/Lsx/LsxServer.cs` (`HandleClientAsync`), `src/Snow.LocalServer/Lsx/LsxAccount.cs` (`OnGameConnected`, `OnGameDisconnected`)
- `src/Snow.App/Host/LsxPresenceBridge.cs` (`Attach`, `OnGamePresence`)
