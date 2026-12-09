# A game folder is followed once, and its end stops every session it started

Status: Accepted

## Context
Snow shows a game as playing (in the app, to friends and on Discord) from `PlayState`'s sessions. `GameTracker`
follows a running game by its install folder: it watches until nothing runs from that folder anymore, then stops the
session. A game can be reported more than once for the same folder: Battlelog's launch, Snow's own start and the
every-few-seconds check for games started elsewhere (`SnowHost` adopting them). Those can come with different game
ids for one folder, for example a Steam copy resolved as `battlefield-4` in one place and `bf4` in another. The
tracker kept one watch per folder, but only stopped the session it was first started with, so the other one stayed
"playing BF4" until Snow was restarted, with nothing running.

## Decision
- The tracker remembers every game id it started a session for under a folder, and stops all of them when the
  folder's game ends. Folders are compared ignoring case and a trailing slash.
- The check for games started elsewhere skips a folder the tracker already follows, so it doesn't start a second
  session for a game Snow already knows is running.

## Consequences
A game that exited no longer stays "playing" in Snow, for friends or on Discord, whatever path reported it.

## Where
- `src/Snow.App/Host/GameTracker.cs` (`Track`, `IsTracking`)
- `src/Snow.App/SnowHost.cs` (the adopt loop)
