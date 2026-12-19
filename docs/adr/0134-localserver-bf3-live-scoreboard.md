# Live scoreboards come from the plugin's BF3 query and from Keeper, in Snow and optionally on Battlelog

Status: Accepted

## Context
Battlelog's server pages had a live scoreboard. For BF4 and Hardline the page fetches it from EA's Keeper service
(`keeper.battlelog.com/snapshot/<guid>`), which still answers. For BF3 the page asked the NPAPI Battlelog Web Plugin
(`launcher.queryServer`), and Battlelog's code says "bf3 is not supported in keeper". With Origin launching, or without
the plugin, the page gives up (`KEEPER_DISABLED`, `NO_PLUGIN`) and shows only a player count. Browsers dropped NPAPI.

The plugin's installer is still on EA's CDN (`battlelog-web-plugins_2.6.2_157-bfws-3ca38766.exe`). Its
`launcher-157-bfws.dll` (`AppLauncher::QueryThreadProc`, `QueryParseResponse`) shows the query: UDP to the game port,
no login. Checked on 6 Dec 2026: 20 of the 33 BF3 servers Battlelog lists answer, including empty ones and a server
bflist doesn't track. The others filter UDP queries or have no address in Battlelog's list.

## Decision
- `Bf3ServerQuery` sends the plugin's query: `FF FF FF FF 'Q' 'P' '_'` plus the gameId (u64 big-endian); the reply's
  last 4 bytes are a challenge, sent back after the same header and gameId. The answer is parsed as the DLL does
  (big-endian numbers, strings as a length byte plus UTF-8): version, sub-version, gameId, mode, map variant, a
  mode-specific score block (tickets, deathmatch kills, Rush tickets and bases, GunMaster levels, CTF flags; unknown
  modes skipped by their length), map, round time only for sub-version 3, max players, queue, teams with player counts
  and factions, then per player personaId, name, clan tag, rank, score, kills, deaths, squad (and role from version 8).
  It is turned into the JSON the plugin handed to Battlelog, so Battlelog's own `createLiveScoreboardData` and
  templates render it unchanged.
- Snow's own server page uses it for BF3 servers bflist doesn't have: the gameId comes from the Battlelog server page
  Snow already reads, the query runs next to Battlelog's name list (1.5 s per try, two tries for the challenge), and
  when it answers its players (team, squad, tag, rank, score, kills, deaths) and tickets replace the names-only list.
- BF4 and Hardline servers bflist doesn't have get the same from Keeper (`KeeperClient`), which needs only the guid,
  so password-protected servers, whose address Battlelog hides, show their scoreboard too. Keeper's snapshot has the
  plugin's format, so one reader (`ServerBrowser.ReadLive`) serves both. Battlelog's own BF4 and Hardline pages show
  the same snapshot to everyone.
- Password-protected BF3 servers stay names-only: Battlelog hides their address (also in the join data), and the game
  sends with unconnected UDP sockets, so the address it gets from Blaze isn't visible without root (checked
  6 Dec 2026 on a joined password server). Asking Blaze for the address ourselves would get around EA hiding it and
  is ruled out.
- The local server answers `/snow/scoreboard?guid=&gameId=` from 3215. It queries only servers in Snow's BF3 list
  (looked up by guid; their own address is used), so a web page can't make Snow send packets elsewhere. It answers
  with the plugin's error statuses when the server doesn't reply. The Battlelog origin is allowed on the `/snow/`
  routes, which only hand out server data.
- On Battlelog itself the scoreboard is optional. Settings → Battlelog → "Set up" opens `/battlelog/`
  (`website/battlelog/index.html`, not linked from the rest of the site, noindex), which explains the install. The
  script, `website/battlelog/snow-bf3-scoreboard.user.js`, for a userscript
  manager, runs at document-start on battlelog.battlefield.com. Battlelog
  publishes its modules as `window[name] = exports`; the script catches the assignment of `base` and `launcher`,
  makes `base.liveScoreboardEnabled` say yes for BF3 on PC and sends `launcher.queryServer` for BF3 to Snow. It has to
  be in place before the page initializes, because the server page picks the live scoreboard or the plain player
  count once.

## Consequences
- Checked on 6 Dec 2026 in Firefox, signed in: a BF3 server page shows the live scoreboard with tickets, squads, tags,
  kills, deaths and score, and keeps updating.
- Nothing in Snow depends on the userscript. Battlelog's scoreboard needs Snow running and a userscript manager
  (Tampermonkey, Violentmonkey); Snow can't add it to the browser itself, on Windows least of all.
- Browsers ask once before a public site may reach `127.0.0.1` (Firefox: local network access). Battlelog's Play
  buttons already need the same permission for Snow.
- Signed out, Battlelog's server page has no join button, which is where its scoreboard code reads the server from,
  so the scoreboard shows only when signed in.
- Servers that filter UDP queries show Battlelog's "no data" message. Their player list stays on Snow's own server
  page (bflist over RCON, or Battlelog's names).

## Where
- `src/Snow.Content/Servers/Bf3ServerQuery.cs`, `src/Snow.Content/Servers/KeeperClient.cs`, `src/Snow.Content/Servers/SquadNames.cs`
- `src/Snow.App/ServerBrowser.cs` (`GetDetailsAsync`), `src/Snow.App/ServerBrowser.BattlelogPage.cs` (`ReadLive`, `ReadGameId`)
- `src/Snow.App/SiteApi.cs` (`/snow/scoreboard`, `BattlelogOrigin`)
- `website/battlelog/snow-bf3-scoreboard.user.js`
