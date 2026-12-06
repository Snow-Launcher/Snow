# The player's current server is read from Battlelog's own presence on the profile page

Status: Accepted

## Context
Battlelog keeps a player's status on the profile page JSON (`/{section}/user/{name}/`, at
`context.profileCommon.user.presence`): while on a multiplayer server, `isPlaying` and `playingMp` with
`serverGuid`, `serverName`, `personaId` and `game`. Battlelog sets it within seconds of the game joining, while
bflist's player lists take a minute or more. Battlelog keeps one "playing" per player across games: with BF3 and BF4
both running, the BF3 page shows the BF4 server. `updatedAt` (Unix seconds) can be old: a status can outlive a game
that crashed. Battlelog's game codes are 2 (BF3), 2048 (BF4), 8192 (Hardline). The Gravatar hash is
`profileCommon.user.gravatarMd5`.

## Decision
Read presence from the profile page and ignore a server whose `game` code belongs to another game than the section
asked about. Expose `updatedAt` so callers can distrust stale entries.

## Consequences
- Depends on Battlelog's page JSON shape.

## Where
- `src/Snow.Core/Battlelog/BattlelogPresence.cs` (`BattlelogPresence`)
