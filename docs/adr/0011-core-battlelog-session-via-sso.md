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
- A running Snow signs in once per account and everything shares that session (`SnowSession.Battlelog`). Before, each
  friend picture, server list, join and friend lookup made its own sign-in. One session works in all three sections
  and has one post checksum. It is replaced after 6 hours, so Battlelog reads the owned games again now and then.
- A session last checked more than a minute ago is checked before use: `/bf3/feed/profileevents/{userId}/` answers with
  `sessionUserId`, which is 0 when signed out. The call changes nothing on the account, unlike `checkIdle`.
- The session belongs to the EA account (its persona ID), not only to Snow's account number: a number is given to the
  next account added once its account is removed.
- A sign-in under way is shared, and goes on when the caller who started it gives up.
- Presence signs its session out when it goes offline, so it is taken out of use first. A join or queue that uses it at
  that moment fails.
- Battlelog itself posts "started playing [game]" (event `GAMEACCESS`) on the profile when it thinks the account got a
  game or expansion. On about 2026-12-10 and again by 2026-12-13 it posted one for everything the account owned. Nothing
  in Snow sends such posts, and the cause isn't known; a sign-in during which EA lists no games is a guess. To find out,
  each sign-in, each change of the games Battlelog has for the account (`userGames` and `userGameExpansions` on the
  page) and each new post's time go to Snow's log. `battlelog-games.json` in Snow's data folder keeps the last state.

## Consequences
- Replaced sessions are not disposed, because another caller may still use them. Their idle connections close by themselves.
- The `snow` command still signs in on each run, because nothing of the session is written to disk.
- An EA account without a `cem_ea_id` persona cannot use Battlelog features.

## Where
- `src/Snow.Core/Battlelog/BattlelogSession.cs` (`BattlelogSession`)
- `src/Snow.App/BattlelogSessions.cs` (`BattlelogSessions`), `src/Snow.App/KeptSessions.cs` (`KeptSessions`)
- `src/Snow.Core/Battlelog/BattlelogAccess.cs` (`BattlelogAccess`), `src/Snow.App/BattlelogAccessLog.cs` (`BattlelogAccessLog`)
