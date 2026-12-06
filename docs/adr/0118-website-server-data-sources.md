# The website asks the visitor's Snow first, then bflist.io, then gametools.network

Status: Accepted

## Context
Snow's website (`website/`, static, for GitHub Pages at `https://snow-launcher.github.io/`) has a server browser
and a join page but no server of its own, so every request runs in the visitor's browser and needs CORS. Checked on
2026-12-03 with real requests from a page on `http://127.0.0.1:8765` in Firefox and with `curl -H Origin:`:

- Snow's site API (`/snow/status`, `/snow/servers?game=`, `/snow/server?game=&guid=` on `127.0.0.1:3215`, see 0053
  and 0054) echoes the origin only for the configured site (`siteOrigin`, default `https://snow-launcher.github.io`)
  and for `http://127.0.0.1` or `http://localhost` on any port. Its list is the complete one: Battlelog merged with
  bflist.io, password-protected servers included. The list carries no players and no tickets; `/snow/server` adds
  players with a `role` (player, commander, spectator, joining), the description and the rotation. It only listens
  while Snow runs with the Battlelog setting on and a Battlelog game owned. Browsers treat `http://127.0.0.1` as a
  secure context, so an https page may call it; Chrome may ask the visitor first (Private/Local Network Access), which
  Snow's `Access-Control-Allow-Private-Network` answer covers for the preflight variant.
- bflist.io (`https://api.bflist.io/v2/<bf3|bf4|bfh|vu>/servers?perPage=100`, paged by `cursor` and `after=ip:port`)
  sends `Access-Control-Allow-Origin: *`. Every page holds full servers with players and team tickets; BF4 players
  carry `type` (0 player, 1 spectator, 2 commander), `team` 0 means still joining. `perPage=10` and `perPage=2`
  answer 400; 50 and 100 work. BF4 had 247 servers in 3 pages, BF3 35, Hardline 9, VU 31.
- gametools.network (`https://api.gametools.network/<bf3|bf4>/servers/?name=&region=all&platform=pc&limit=250`)
  echoes any origin. It has no players in its lists, caps `limit` at 250 (BF4 returned 200, not every server), names
  fields per game differently (`prefix`/`server`, `currentMap`/`map`, `serverId`/`gameId`) and includes a map image
  URL. Its Hardline list answered 500 without CORS headers; it has no VU.
- GameTracker (gametracker.com) has BF3/BF4 pages but no public JSON API and no CORS, so a browser can't use it.
- Map banners come from Battlelog's CDN (`cdn.battlelog.com/.../map_images/992x164/<code>.jpg` for BF3, VU and BF4;
  Hardline's own table on `eaassets-a.akamaihd.net`), the same addresses the app uses (0085). They load as images
  without CORS and without a referrer check.

## Decision
- The site first asks `/snow/status` with a 2 s timeout. If Snow answers, lists and players come from Snow, and the
  page says "Connected to Snow on this PC".
- Otherwise, and when Snow's list fails, the list comes from bflist.io (shown page by page while it loads), and the
  page says it is the public list, that some password-protected servers are missing, and offers "Get Snow".
- When bflist.io fails, BF3 and BF4 fall back to gametools.network, which shows the list and map but no scoreboard.
- All sources are normalized in `website/js/sources.js` into one server shape (`guid`, `name`, `players`,
  `maxPlayers`, `queue`, `map`, `mapLabel`, `mode`, `region`, `country`, `password`, `image`, `detail`), and players
  into teams (up to four, for squad deathmatch), a commander under each team, spectators and joining players.
- Lists are kept 60 seconds in the page, like Snow's own cache, and refreshed every minute while the tab is visible.
- Joining always goes through `snow://<game>/join/<guid>` (password as `pw`, `role=spectator` for spectating), which
  needs Snow installed but not running; the page never calls a join endpoint. `join.html?game=&server=&name=&squad=`
  is the shareable link: it looks the server up, asks for a password when the server has one, and otherwise opens the
  snow:// link after at most 2.5 s.
- A page that defines `window.SNOW_SNAPSHOT` (only the offline preview does) shows that saved bflist.io list when
  no source answers, marked as a saved copy.
- `?snowport=<port>` points the site at another local port, for testing against a mock of the site API.
- The site lives in this repo, so a site change and the code change it describes share a commit. It is served at the
  root address from the `Snow-Launcher/snow-launcher.github.io` repo, which holds only the published files:
  `.github/workflows/pages.yml` copies `website/` there (with `.nojekyll`) and pushes, using a deploy key with write
  access to that repo only, kept as the `SITE_DEPLOY_KEY` secret. It runs by hand and on every push to main that
  changes `website/`. The origin `https://snow-launcher.github.io` is what `siteOrigin` allows; `404.html` is the one
  page with root-relative links.

## Consequences
- Without Snow the list misses Battlelog-only servers, and Snow's own Battlelog requests never run for visitors.
- Snow's site API answers only its configured origin, so a site on another domain needs `snow settings siteorigin`.
- The site breaks quietly in parts when a public API changes its shape; the page then shows that no list could load.

## Where
- `website/js/sources.js` (`listServers`, `serverDetail`, `findServer`, `fromBflist`, `fromSnow`, `fromGametools`)
- `website/js/servers.js`, `website/js/join.js`
- `src/Snow.App/SiteApi.cs` (`SiteApi.IsAllowedOrigin`)
