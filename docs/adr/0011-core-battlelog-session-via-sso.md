# A Battlelog session is minted from the EA access token through Battlelog's own SSO client

Status: Accepted

## Context
Battlelog has its own EA OAuth client, `battlelog`, whose redirect is
`https://battlelog.battlefield.com/sso/?tokentype=code`. Redeeming a code there sets the `beaker.session.id` cookie.
Join and other POST endpoints need the session's post checksum, which only the landing page carries
(`"postChecksum":"<hex>"`). Battlelog pages list other players' personas too, so scraping the soldier from a page can
pick the wrong account. A redirect to EA's login page instead of a code means the access token was not accepted
silently. Battlelog's own scripts call its data endpoints with `X-Requested-With: XMLHttpRequest`; page-style calls
add `X-AjaxNavigation: 1`, but endpoints such as the server browser's `getServers` redirect such a "navigation" to
their page, so those must be sent as a plain XHR.

## Decision
- Ask `accounts.ea.com/connect/auth` (redirects off) for a code for `client_id=battlelog` with the held access
  token, follow `/sso/?tokentype=code&code=...` in a cookie-aware client, then read `postChecksum` from `/bf3/`.
- The soldier comes from EA's identity API, `https://gateway.ea.com/proxy/identity/pids/me/personas` with
  `X-Expand-Results: true`: the persona in namespace `cem_ea_id` is the Battlefield persona.
- Browser sign-in addresses redeem a fresh code. `/{section}/sso/?tokentype=code&code=...` lands on that game's page
  (plain `/sso/` always lands on `/bf4/`); the other form passes the game as `state`. Battlelog will not land on any
  other page after a sign-in.
- `GetAjaxAsync` sends both headers; `GetXhrAsync` only `X-Requested-With`.

## Consequences
- An EA account without a `cem_ea_id` persona cannot use Battlelog features.

## Where
- `src/Snow.Core/Battlelog/BattlelogSession.cs` (`BattlelogSession`)
