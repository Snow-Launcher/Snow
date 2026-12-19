# Battlefield 1 servers come from EA's Battlefield service, the one the Battlefield launcher uses

Status: Accepted

## Context
Battlelog has no Battlefield 1 servers: its BF1 tab links to EA's web companion, which is gone (404). bflist.io doesn't
cover BF1. Since its December 2026 update, BF4 starts with a launcher that is a downloaded web app ("sparta-client",
build `release-bf4pc-bf1dlc1`, cached at `Documents/Battlefield 4/twinkle/bundle.js`). It has a BF1 tab with a server
browser, fed by EA's Battlefield service:
- JSON-RPC 2.0 posted to `<gateway>/jsonrpc/pc/api?<method>`, the session in an `X-GatewaySession` header.
- Sign-in: an EA auth code for the client `sparta-backend-as-user-pc` (BF4 asks the EA app for it with `GetAuthCode`),
  then `Authentication.getEnvIdViaAuthCode { authCode, locale }` returns a `sessionId`.
- `GameServer.searchServers { filterJson, game: "tunguska", limit }`: `filterJson` is a JSON string
  `{ "version": 6, "slots": { … } }`. At most 200 servers come back per request, with `hasMoreResults`.
- `GameServer.getServerDetails { game, gameId }` adds the rotation (`mapPrettyName`, `modePrettyName`) and the
  settings by section, and FairFight and PunkBuster flags.
- A join reserves a spot with `Game.reserveSlot { game, gameId, gameProtocolVersion, currentGame, settings: { role } }`,
  then BF4 asks the EA app to start BF1 with LSX `StartGame`.

Checked against the live service on 2026-12-19 with the active account, outside the game: the gateway is
`https://sparta-gw.battlelog.com`. Without a free-slot filter the 200 servers are mostly empty ones; the free-slot keys
(`none` = full, `oneToFive`, `sixToTen`, `tenPlus`) return only servers with players. All four in one request gave all
146 populated servers in about 0.2 s. Servers carry no IP address (only a ping site such as `brz`) and no player names.
The launcher has no gateway call for a server's players either: its player list comes from a running BF1
(`tunguska.getPlayerList`), and the `RSP.*` calls are for server admins. gametools.network lists a BF1 server's players
by `gameId` (`/bf1/players/?gameid=`, no sign-in): teams (`teamOne`, `teamTwo`), `que` and `loading`, each player with
name, rank, latency and platoon, but no score, kills or squad.

## Decision
- `SpartaGateway` signs in with an auth code Snow gets for the active account (`SnowSession.GetAuthCodeAsync`), keeps
  the session, and signs in again once when the service refuses a request. A new gateway is made when the active
  account changes.
- The list is one `searchServers` request with all four free-slot keys; if the service says there are more, one
  request per key is added and the results merged by GUID. Empty BF1 servers aren't listed.
- BF1 is a game of the server browser (`bf1` in `ServerBrowser.Games`, the desktop app's server tab, `snow servers
  bf1`, the site API) for accounts that own Battlefield 1. Its servers have no IP, so they aren't pinged; official servers
  show the preset "Official". Selecting one loads the description, rotation and rules from `getServerDetails` and,
  at the same time, the players from BF1's Blaze server (ADR 0146). Players are shown by team with ping, ordered by
  rank; those loading in are "joining". If either part fails, the other is still shown.
- Joining BF1 servers is off, in the app and the CLI, with a note to join from the Battlefield launcher: Snow doesn't answer
  `StartGame` yet, and its contents haven't been seen (BF1 wasn't installed).

## Consequences
- The list needs a signed-in EA account and EA's service; there is no fallback source for BF1.
- BF1 players have no score, kills or squad, and there is no ping to the server and no friends-on-server marker for BF1.
- The list and details use only calls the Battlefield launcher makes for the same account; the players don't (ADR 0146).

## Where
- `src/Snow.Content/Servers/SpartaGateway.cs`
- `src/Snow.App/ServerBrowser.Gateway.cs` (`GatewayListAsync`, `FromGateway`, `GatewayDetailsAsync`), `src/Snow.App/SnowSession.cs` (`GetAuthCodeAsync`)
- `src/Snow.Gui/ViewModels/ServersViewModel.cs` (`Owns`, `SelectedJoinable`), `src/Snow.Cli/Commands/ServerCommands.cs`
