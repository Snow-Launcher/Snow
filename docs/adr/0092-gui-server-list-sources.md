# The server browser merges bflist.io with Battlelog and keeps the last good list

Status: Accepted

## Context
bflist.io lists every server it knows together with its players (teams, scores, ranks), so scoreboards and friends
on servers need no further request; it does not report spectator slot counts. Battlelog lists servers bflist misses
(often private ones) and spectator slots, but gives only names for players (no teams or scores) and a rank of 0 that
means "unknown". Battlelog's per-server player list adds soldier ids, clan tags, EA names and Gravatar hashes. BF3,
BF4 and Hardline servers have a Battlelog page (description, message, rotation, rules); VU servers do not. Many
servers share one machine. Networks drop briefly (a Wi-Fi reconnect).

## Decision
- `ServerListCache` merges bflist's list with Battlelog's, fetched once and kept until a refresh; switching games or
  opening a game page shows what is known at once. A server only Battlelog lists gets its players on first
  selection, kept until the next refresh. Battlelog's player list for a server is one request, kept a minute.
- A list that cannot be had does not replace the last good one: it is shown (from memory, or from disk after a start
  without network) with "Couldn't refresh: showing the list from HH:mm."
- The ping is measured once per machine (IP) and per fetched list; pings known from before are kept. A server not
  measured yet passes the ping filter.
- While the Servers page is visible the list refreshes every minute (one bflist request for the game shown).
- A list that could not be had is asked again after 10, 20 and 40 s (one timer, stopped while the page is hidden or
  another game is chosen), and at once when the network comes back.
- Filters are kept in memory, per game, and saved half a second after the last change; their choices are lists
  updated in place, so a control never sees a new list and never writes its choice back (see 0096).
- The selected server's details combine bflist's fresh state with its Battlelog page (asked once, kept until the
  next refresh, re-asked quietly so the rotation's "now" moves on). Preset, tick rate and FairFight come from the page,
  else from Battlelog's list. Without fresh bflist players, the ones on screen stay.
- Spectate is offered only where spectator slots are known: Battlelog's count, or someone spectating right now.
- Ranks are taken only from bflist's scoreboard. Regions show as people write them (bflist's `NAm`, `SAm`, `Afr` as
  NA, SA, AF). A player search needs at least 2 letters. The queue length is Battlelog's count from the server
  page while waiting, else the list's, never less than your own place.

## Consequences
- Friends on servers and scoreboards cost no extra requests for bflist servers.
- Data can be up to a minute old.

## Where
- `src/Snow.Gui/Services/ServerListCache.cs` (`ServerListCache`)
- `src/Snow.Gui/ViewModels/ServersViewModel.cs` (`ServersViewModel`)
- `src/Snow.Gui/ViewModels/JoinStatusViewModel.cs` (queue position)
