# Battlefield V servers come from EA's Battlefield service on its own host

Status: Accepted

## Context
ADR 0145 lists BF1 servers from EA's Battlefield service at `sparta-gw.battlelog.com`, which refuses BFV
(`casablanca` and `bfv` are "malformed"). BFV's in-game menus are the same kind of downloaded web app ("Twinkle"
`bundle.js`) and its exe signs in with the same client (`sparta-backend-as-user-pc`); the game hands the web app its
gateway host, which isn't in the exe or `Data/initfs_Win32`.

Checked live on 2026-12-19 with the active account (which owns Battlefield V), outside the game:
- `sparta-gw-bfv.battlelog.com` is BFV's gateway: the same JSON-RPC calls and sign-in as BF1, with
  `game: "casablanca"`. `searchServers` with the four free-slot keys returned 154 populated servers in one request.
- 144 of them had no `guid` (only community servers have one); all had a `gameId`.
- `getServerDetails` adds the rotation, settings and owner; there is no `getFullServerDetails` and no player list.
- BFV's Blaze service is `battlefield-casablanca-pc` (`bfvprapp-03.ea.com:11073` from EA's redirector), but its Blaze
  client id is in BFV's game data, not in `bfv.exe` or `initfs_Win32`; 20 plausible names were "client_id is invalid".

## Decision
- `SpartaGateway` is made for one `SpartaGame` (code and endpoint): `Bf1` (`tunguska`, `sparta-gw.battlelog.com`) and
  `Bfv` (`casablanca`, `sparta-gw-bfv.battlelog.com`). Each has its own session; the server browser keeps one per game
  for the active account.
- `bfv` joins the server browser (desktop app for accounts that own Battlefield V, `snow servers bfv`, the site API) the
  way `bf1` did: no IP and no ping. Snow doesn't join BFV servers: BFV ignores a server it's started for (ADR 0152).
- A server without a `guid` is keyed by its `gameId`.
- BFV details show the description, rotation and rules (players: see Consequences).

## Consequences
- BFV players come from BFV's Blaze server since 2026-12-19: its anonymous preAuth answer names the client id
  (`CLID` = `BF19-PC-SERVER-BLAZE`), and `BlazeRoster` is made per game (`BlazeRosterGame.Bf1`, `.Bfv`) with BF1's
  sign-in (`login` 1/10) and `getFullGameData`. BFV's roster has two teams and spectators; queued players are not in it.
- Favorites of GUID-less servers are keyed by `gameId`, which may change when EA restarts the server.

## Where
- `src/Snow.Content/Servers/SpartaGateway.cs` (`SpartaGame`, `ReadServer`)
- `src/Snow.App/ServerBrowser.cs` (`IsGatewayGame`), `src/Snow.App/ServerBrowser.Gateway.cs` (`Gateway`, `GatewayListAsync`, `GatewayDetailsAsync`)
- `src/Snow.Gui/ViewModels/ServersViewModel.Details.cs` (`HasRanks`), `src/Snow.Cli/Commands/ServerCommands.cs`
