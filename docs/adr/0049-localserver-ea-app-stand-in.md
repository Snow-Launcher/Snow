# Snow.LocalServer stands in for the EA app's local servers

Status: Accepted

## Context
EA games and Battlelog expect the EA app to be running: games connect to its LSX (Origin SDK) socket, and
the Battlelog web page talks to its local HTTP launcher on ports 3215 and 4219 and follows the game's live
state. Without a stand-in, games cannot launch or be tracked unless the EA app runs.

## Decision
`Snow.LocalServer` holds the servers that `snow serve` hosts in place of the EA app: the LSX server
(`LsxServer`), the Battlelog launcher (`BattlelogServer`) with its live game-state tracking
(`BattlelogGameState`), and the EA client redirect (`EaClientRedirect`). It depends only on `Snow.Core`
(game profiles, the game-state pipe watcher). LSX answers are built in code (`LsxResponses`); the
Battlelog web-plugin responses (`Battlelog/Templates/*.json`) are embedded resources.

What a request means for a particular account (which game an offer id is, the user's license, entitlements,
friends) is not decided here: the servers call back into the host through delegates (`LsxAccount`, the
`BattlelogServer` constructor callbacks, `SiteApi`).

## Consequences
- The servers stay dumb protocol endpoints that can be tested without EA.
- The per-game knowledge in this project is limited to the Battlelog tag and pipe table
  (see `localserver-battlelog-game-state-stream`).

## Where
- `src/Snow.LocalServer/Snow.LocalServer.csproj`
- `src/Snow.LocalServer/Lsx/LsxAccount.cs` (`LsxAccount`)
- `src/Snow.LocalServer/Battlelog/BattlelogServer.cs` (`BattlelogServer` constructor)
