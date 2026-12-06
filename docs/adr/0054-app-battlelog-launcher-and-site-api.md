# Snow answers Battlelog's local launcher ports and coalesces Battlelog's repeated launch requests

Status: Accepted

## Context
Battlelog's Play and Join buttons talk to a local launcher on `127.0.0.1:3215` and `:4219` (normally the EA app).
A Play/Join is a POST carrying the server reservation's command line; `/killgame` ends the running game. A single Join
makes Battlelog POST the launch several times in quick succession, each with different debug arguments appended, and
these POSTs arrive on separate threads. Battlelog's second-join flow is launch, then `/killgame`, then a relaunch with the
same command line. The games are single-instance. Battlelog may put a login token in `cmdParams`. A launch from the
Battlelog site does not say which server it joins.

## Decision
- Snow listens on both ports when the setting is on and the user owns a Battlelog game (BF3, BF4, Hardline).
- Launches within 8 seconds of the last one are coalesced; outside that window a repeat for the server already running
  is skipped (a genuine server switch comes much later). The check and the claim happen under one lock so two
  concurrent POSTs cannot both start the game. `/killgame` clears the debounce so the relaunch of the second-join flow is
  not dropped.
- Every launch gets a fresh access token (the host may run for days) and LSX, because games that do not use LSX (BF3)
  simply never connect.
- The launch command line is logged with secrets masked: values of keys that hint at a secret and any long opaque run,
  keeping the server GUID, game id and role visible.
- After a launch from the Battlelog site, the server is found afterwards (see the own-server detection ADR).
- The same listener on 3215 answers Snow's website under `/snow/status`, `/snow/servers?game=` and
  `/snow/server?game=&guid=`: Battlelog's complete server lists (including password-protected servers, which no public
  list has) merged with bflist.io, and a server's players. Only server data, never account or friends data. Allowed
  origins are the configured website (`siteOrigin`, else Snow's GitHub Pages site), Battlelog itself (for the BF3
  scoreboard, [0134](0134-localserver-bf3-live-scoreboard.md)) and `http://127.0.0.1`/`localhost`
  for development. Lists are cached 60 seconds so page views do not each hit Battlelog.
- A launch from the Battlelog site checks the game's license (`EnsureLicenseAsync`) before the cloud-save check, the
  same as Snow's own starts, unless the game already runs from that folder. A license already checked in this prefix
  is skipped; a new one is requested only when it doesn't match this machine.
- Requests are handled asynchronously: a launch (license check, cloud saves, the leftover-processes question, the
  start itself), server pings and site requests wait without holding a thread, so a slow step doesn't stall other
  requests.
- The ping answer is serialized as JSON, so an odd address can't break it. Exceptions are caught by type; a request
  that fails for another reason is logged and answered with 500 instead of being dropped silently.

## Consequences
Snow and the EA app cannot both own these ports; Snow reports when binding fails. Joining from Battlelog works without
the EA app.

## Where
- `src/Snow.App/Host/BattlelogLauncher.cs` (`BattlelogLauncher`)
- `src/Snow.App/SiteApi.cs` (`SiteApi`)
