# bflist.io is the source for live server details and the only list of Venice Unleashed servers

Status: Accepted

## Context
bflist.io's public API v2 (`https://api.bflist.io/v2/`) lists live servers with players for Battlefield 3, 4, Hardline
and Venice Unleashed, and can say which server a player (by in-game name) is on. It does not cover every server, so
Battlelog is still asked for BF3/BF4/BFH, but it has more detail and is the only place VU servers are listed.
- For BF3/BF4/Hardline a server's `guid` is the Battlelog server GUID, which a Battlelog join takes; for VU it is VU's
  server id, which VU's `join/<id>` takes.
- A single server is addressed as `servers/<ip>:<port>` with the game port; Snow escapes the address it puts there.
- The list pages with a `cursor`; the list changes while it is read, so a server can show up on two pages.
- An unknown player or server is answered with 404.
- A player's `type` is 0 player, 1 spectator, 2 and 3 commander (BF4). Team tickets are decimals (e.g. 998.397) or
  missing.
- Some fields are left out (players on an empty server, a missing name).

## Decision
`BflistClient` reads every page (100 a page) for a list, keeps the first copy of a server that shows up on more than
one page (by `ip:port`), stops when a cursor comes back that it already followed, maps 404 to null, and normalizes missing fields so callers
need no null checks. The server browser merges bflist.io with Battlelog's list; `friends join` uses bflist's player
lookup as one way to find a friend's server.

## Consequences
- VU support depends on a third-party service.
- A server that is not listed in either source right now can still be joined by GUID.
- Every `BflistClient` without its own `HttpClient` shares one, with pooled connections renewed every 5 minutes, so
  the self-refreshing server lists don't open new connections on each refresh. The client is no longer disposable.

## Where
- `src/Snow.Content/Servers/BflistClient.cs`
- `src/Snow.Cli/Commands/ServerCommands.cs` (`FindServerAsync`)
- `src/Snow.Cli/Commands/FriendsCommands.cs` (`JoinFriendAsync`)
