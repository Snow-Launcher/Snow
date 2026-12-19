# The server browser merges bflist.io with Battlelog's list and never touches Battlelog's saved filter

Status: Superseded by 0149 and 0150 (Snow no longer reads Battlelog's server list for any game)

## Context
bflist.io lists every server with its players (in a few paged requests), including Venice Unleashed, but misses
password-protected servers and has no queue or spectator data. Battlelog's own browser has those, but a filtered list
request overwrites the user's saved Battlelog browser filter. Battlelog names modes and maps by code. Facts about
Battlelog's data:
- Server show page: `context.server.extendedInfo { desc, message }`, `maps.maps [{ map, mapMode }]`,
  `context.server.maps { currentMapIndex, nextMapIndex }` (-1 when not said; most servers leave it at -1),
  `context.server.settings` (codes), `context.server.preset` (numbers). Numbers come as numbers or strings ("0").
  Descriptions carry HTML (mostly links).
- Settings: a percentage is of the game's default (100 = default); a switch is 1 or 0; seconds and counts are numbers,
  0 meaning off.
- `getPlayersOnServer`: `players[].persona.user.username` (or `persona.personaName`), soldier id and clan tag; no team,
  score or ping.
- bflist reports tickets with decimals (998.397); bots report ping 65535. Server names are padded with spaces to sort
  higher on Battlelog.
- A player's profile `playingMp` names the server they are on.

## Decision
- Both lists are fetched at once and merged by GUID: bflist's details win; Battlelog adds the queue, spectator and
  queue sizes, tick rate, FairFight, preset and a password flag. Battlelog-only servers get mode and map names from
  servers both lists carry, else BF4's table, else Battlelog's own mode table.
- Snow fetches Battlelog's list in a way that does not change the saved filter (see `BattlelogServerList`), then filters
  and sorts locally (friends first; players: fullest first; ping: unmeasured last). Ping is measured with ICMP.
- Tickets are floored to whole tickets; pings outside 1..9998 are dropped; names have space runs collapsed.
- Server details: Battlelog's show page for description, rules and rotation (BF3/BF4/Hardline), bflist for players by
  team, Battlelog's player names when bflist does not list the server. The current map is Battlelog's index when set,
  else the first rotation entry with the running map.
- The last shown list is remembered so "join 3" works; favourites and recent servers (15 kept) live in
  `LocalApplicationData/Snow/servers.json`, read and written on each call so CLI, host and app share one state.

## Consequences
Password-protected servers show up when signed in; VU servers come from bflist alone.

## Where
- `src/Snow.App/ServerBrowser.cs` (`ServerBrowser`)
- `src/Snow.App/ServerBookmarks.cs` (`ServerBookmarks`)
