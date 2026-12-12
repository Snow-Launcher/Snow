# The Battlelog launcher on 3215/4219 answers Battlelog only, with canned responses and live play state

Status: Accepted

## Context
The Battlelog web plugin talks to a local launcher on `127.0.0.1:3215` (requests) and `:4219` (the live
game-state stream). Snow answers both itself. Endpoints:

| Request | Answer |
|---|---|
| `GET /game/status?masterTitleId=NNN` | the account's offers for that title, built from real data |
| `GET /ping` | `{"resp":"pong"}` |
| `GET /game/launch/status/{id}` | `{"status":"WAITING_FOR_LOGIN"}` |
| `POST ?offerIds=...&cmdParams=...` | launch the matching game |
| `POST ?ipAddrList=a,b,c` | ping those servers (server browser) |
| `GET :4219 ...` | current `{TAG}-GAME\t{state}` or `GAMEISGONE` |
| `GET :4219/killgame` | kill the game |

Facts about Battlelog's page:
- It can only POST offer ids that appear in the `/game/status` JSON for its master title, so that JSON
  lists every edition/SKU it might send, including a subscription offer that differs from the base-game
  offer the account owns (e.g. BF4's `OFB-EAST:...@subscription`).
- Which game an offer id maps to is account-specific (editions and SKUs differ per account).
- Its `isGameRunning` reads the base offer's `playState` from `/game/status` (`PLAYING` means running).
  `selectMainGameOffer` picks whichever `BASE_GAME` offer is installed, and a title can list more than one
  (BF4 has two).
- Its kill loop ignores the `/killgame` response and re-checks `isGameRunning` through `/game/status`.
- It calls `:4219/killgame` with jQuery `$.ajax` (a cross-origin XHR GET, not JSONP or an image), both from
  `killGame` and from `checkConnection`, which only looks at whether the request timed out (Battlelog's
  `bundle_base_bottombundles` script, checked 2026-12-06). A cross-origin XHR always carries `Origin`.
- A server browser posts about 35 IPs to ping; most drop ICMP and hit the full timeout. Pinging one by one
  takes tens of seconds, the page's ping XHR times out, and that wedges its ping queue for the session.

## Decision
- `/game/status` is built per request from the account (`BattlelogOffers`), not from recorded files. Until
  6 Dec 2026 it served fixed JSON recorded on someone else's machine: every DLC
  "installed", base offers of other editions (BF4 `OFB-EAST:109546867`), and a Medal of Honor: Warfighter set
  Snow doesn't support. An account with another edition got "an offer we can't place".
  - Every owned base offer of the title (the Battlelog map from `GameResolver`) is listed twice: as is and with
    `@subscription`, the form Battlelog posts for EA Play copies. `INSTALLED` when the install is found
    (checked at most every 10 s), else `NOT_INSTALLED`.
  - Games bought on Steam or another store count too (`OtherStoreGames`, matched to BF3, BF4 or Hardline by store
    slug), listed with their own offer id. Until 9 Dec 2026 only games bought from EA did: a Steam-only Hardline owner
    had no Battlelog game, so Snow didn't open the ports and Battlelog asked for the EA app.
  - Base offers carry the installed version as `localVersion` (Snow's build record, else the manifest's
    `gameVersion`, else `1.0.0.0`). With `"0"` Battlelog showed "Something went wrong (NaN 18)": it splits
    the version at its dots.
  - The owned DLCs of the title (`LibraryService.FindDlcsAsync`, loaded in the background and kept 10 min) as
    `PDLC`, `INSTALLED` only when their files are complete. The first answer after Snow starts waits up to 10 s for
    that list. Until 10 Dec 2026 it went out without DLCs, so a join right after a start asked to install an
    expansion that was installed, and Retry a few seconds later worked.
    EA's owned-content list only has DLCs bought from EA. For BF3, BF4 and Hardline Snow also reads the game's
    entitlement group (`BF3PC`, `BF4PC`, `HavanaPC`) and adds every `Expansion` or `Addon` of that title found there that EA
    marks as downloadable (`isDownloadable`; not Premium, which has nothing to download), so DLCs that came with a
    Steam copy count too (`OtherStoreGames.FindExpansionsAsync`). BF4's free Night, Community and Legacy
    Operations are `Addon`s; weapon and unlock kits are too, but EA has no download for those. Until 9 Dec 2026 Battlelog told a Steam-only
    Hardline owner they didn't own its DLCs; until 10 Dec 2026 a non-empty `contentId` stood in for downloadable,
    which Hardline's Getaway and Criminal Activity lack, so a Steam-bought Getaway was still missing.
  - BF3's expansions whose maps are in the game's own folder (`BaseGameMaps.Packs`, 1.6.0.1 and later) are always
    listed as `INSTALLED`, with the offer ids Battlelog's script maps to them (`Bf3PackOffers`). Back to Karkand
    (`OFB-EAST:41331`) is not downloadable at EA, so the DLC list above never has it. Battlelog's script counts it as
    installed as soon as its offer is listed, whatever its state, and otherwise refuses a join to every server with it
    in the rotation, also on a base map, when the player owns it. An older BF3 lists it when `Update\Xpack1` exists.
    Until 12 Dec 2026 it was missing.
  - A title the account doesn't own gets HTTP 404 `{"masterTitleId":"NNN","error":"OFFERS_NOT_FOUND"}`, as the
    EA app answers.
- Base offers are `PLAYING` only while the game's process is alive, otherwise `READY_TO_PLAY`.
- `/killgame` kills the game and acks; `/game/status` reporting it stopped is what ends Battlelog's loop.
- The offer-to-game resolution and the launch itself are a caller-supplied callback; a `false` answer
  means "not an offer we own or can launch" (HTTP 500), success is 202.
- Server pings run in parallel with a 1 s timeout each; failures report `time: -1`.
- **Security:** POSTs are accepted only with `Origin: https://battlelog.battlefield.com`. Otherwise any web
  page visited while `snow serve` runs could POST a launch (with an arbitrary command line and the user's
  EA token in the game's environment) or make the PC ping arbitrary hosts.
- **Security:** `GET :4219/killgame` kills the game only with the same `Origin: https://battlelog.battlefield.com`
  as the POSTs (`IsBattlelogOrigin`); anything else, including no `Origin`, gets 403 without a CORS header and is
  logged. Otherwise any page could end the user's game with an `<img src>`. A Battlelog `Referer` is not
  accepted in place of `Origin`: Battlelog's own calls always carry `Origin`, while an image on a Battlelog page
  would send only the `Referer`. A refused probe from `checkConnection` still answers at once, so it still
  counts as a connection.

## Consequences
- Battlelog launches and tracks BF3, BF4 and BFH with no EA app running.
- No recorded files ship with Snow; any edition, and EA Play copies, can be launched from Battlelog.
- Battlelog sees DLC you don't own or haven't installed as such.

## Where
- `src/Snow.LocalServer/Battlelog/BattlelogServer.cs` (`BattlelogServer`, `Handle`, `PingServers`, `IsBattlelogOrigin`), `BattlelogOffer.cs`
- `src/Snow.App/Host/BattlelogOffers.cs`
- `src/Snow.App/GameResolver.cs` (`BuildBattlelogMapAsync`, `BattlelogCandidates`)
