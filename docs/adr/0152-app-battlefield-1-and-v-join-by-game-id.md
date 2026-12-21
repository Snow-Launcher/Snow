# Battlefield 1 joins by starting the game with the server's game id; Battlefield V can't

Status: Accepted

## Context
BF1 and BFV servers come from EA's Battlefield service (ADR 0145, 0147) with a Blaze `gameId` and no IP; Battlelog
doesn't join them. BF4's own launcher (`State_Sparta`) lists BF1 and BFV servers too. Joining a BF4 server there
stays inside BF4. Joining a BF1 server there sends the EA client an LSX request, seen on 2026-12-21:

`<StartGame GameId="190132" MultiplayerId="1026023" CommandLine="-gameId &quot;11635471460433&quot; -gameMode &quot;MP&quot; -role &quot;soldier&quot; -asSpectator &quot;false&quot; -parentSessinId -joinWithParty &quot;false&quot;" version="3" />`

`MultiplayerId` is BF1's content id, `CommandLine` is what the game is started with, and the game joins the server
itself. The EA app's answer wasn't recorded. BFV's request wasn't captured; it is assumed to look the same.

BFV doesn't join this way. Tested on 2026-12-21: started with the same arguments (quoted and unquoted), and with
`-joinFriend <personaId>` of a player on the server, it stays in its menu, although the arguments reach it (a
`-PerfOverlay.DrawFps 1` added to the same start showed). Reading bfv.exe statically: it parses `gameId`, `gameMode`,
`role`, `asSpectator`, `joinWithParty`, `joinFriend`, `parentSessionId` and `serverPassword` and hands them to its
menu as `crossLaunch`, like BF1. BF1's menu only uses `crossLaunch` for statistics and to skip the start screen; the
join itself is bf1.exe's `State_ConnectToGameId`, which bfv.exe doesn't have. BF4's launcher no longer lists BFV
servers either.

## Decision
- The LSX server answers `StartGame` through `LsxAccount.StartGameAsync`. Snow's host (`LauncherStarts`) finds the
  game whose cached catalog entry has that content id (`GameCatalogCache.KeyForContent`), starts it the normal way
  with the command line added (`LaunchOptions.GameArgs`), and answers `ErrorSuccess` with code 0 once the start
  has begun. Otherwise it answers `ErrorSuccess` with Origin's general error code (`0xA0000000`) and a description.
- Only a join command line is passed on (`LauncherJoinArgs.Clean`): the flags `gameId` (digits, required),
  `gameMode`, `role`, `asSpectator`, `parentSessinId` (sic), `parentSessionId` and `joinWithParty`, with plain values.
  Anything else refuses the whole request. Any local program can send LSX requests, so this keeps the request from
  starting a game with other arguments.
- Snow's own server browser joins `bf1` the same way (`LaunchService.JoinAsync`): it starts the game with
  `-gameId "<id>" -gameMode "MP" -role "soldier|spectator" -asSpectator "false|true" -joinWithParty "false"`, plus
  `-serverPassword "<p>"` when the server has a password (BF1's `LaunchParams` has the field). A password with a space,
  quote or dash, or longer than 64 characters, is refused: the game splits its command line at dashes
  (`LauncherJoinArgs.IsPassablePassword`). `serverPassword` is also on the `StartGame` allowlist.
- `ServerBrowser.JoinId` is the `gameId` for `bf1`, none for `bfv` (`ServerBrowser.CantJoin` says to join from inside
  Battlefield V), and the Battlelog GUID for the others. The server list, details and players stay.
- `bf1` is a known game (`KnownGames.Bf1`, slug `battlefield-1`), so the server browser, the CLI and the host resolve it.
- A join start doesn't go through Steam even when "Launch via Steam" is on: Steam's start can't carry the arguments.

## Consequences
- If the game is already running, Snow's own join refuses and asks to close it first; the game's own browser joins
  from inside.
- Snow's join dialog ends at "Handed to the game": BF1 and BFV don't report their loading to Snow.
- BF1's and BFV's starts with arguments go through EA's anti-cheat launcher like any start; the arguments reach the game
  only if that launcher passes them on.

## Where
- `src/Snow.Core/Game/LauncherJoinArgs.cs`, `src/Snow.LocalServer/Lsx/LsxServer.cs` (`StartGame`),
  `src/Snow.LocalServer/Lsx/LsxResponses.cs` (`Failure`), `src/Snow.App/Host/LauncherStarts.cs`,
  `src/Snow.App/LaunchService.cs` (`JoinByGameIdAsync`), `src/Snow.App/Launch/DirectLauncher.cs`,
  `src/Snow.App/ServerBrowser.cs` (`JoinId`), `src/Snow.Content/Library/GameCatalogCache.cs` (`KeyForContent`)
