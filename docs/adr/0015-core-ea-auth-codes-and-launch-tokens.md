# Game auth codes and the OOA launch token are minted from the access token at EA's authorize endpoint

Status: Accepted

## Context
Games need EA credentials of other forms than the JUNO access token:
- A game's LSX `GetAuthCode` asks for a short-lived authorization code scoped to another EA client id; the game trades
  that code with EA for its own online session.
- The EA app hands a game a short-lived opaque token as `EALaunchUserAuthToken`. The game's online activation (OOA)
  uses it to fetch a license itself, including the DRM GameToken when the game asks for one (BFH). Given the long JWT
  access token instead, the game cannot, and falls back to its own login window.
EA's `connect/auth` answers with a redirect: the result is in the redirect's fragment (EA's custom `qrc` scheme) or
its query string. A redirect to `https://signin.ea.com` means the token was not accepted silently (expired, 2FA, bad
signature).

## Decision
- Auth codes: GET `https://accounts.ea.com/connect/auth` with redirects disabled, `client_id=<game's client>`,
  `response_type=code`, `sbiod_enabled=false`, `pc_sign`, a random `nonce`, and `access_token=<token>`; read `code`
  from the `Location` fragment, else its query.
- Launch token: the same endpoint as `JUNO_PC_CLIENT` with `response_type=token`, `token_format=OPAQUE`,
  `expires_in=550`, PKCE, and the scopes the EA app requests (`basic.commerce.cartv2 service.atom dp.client.default
  signin social_recommendation_user basic.optin.write basic.commerce.cartv2.write basic.billing
  external.social_information_ups_admin`); read `access_token` from the redirect.
- A redirect to `signin.ea.com` is treated as "needs interactive sign-in".
- EA's protocol puts the access token in the URL's query; these URLs are never logged.

## Consequences
- Both depend on EA's undocumented redirect shape and scopes.
- The opaque token lives about nine minutes, so it is minted right before launch.

## Where
- `src/Snow.Core/Auth/NucleusAuthCode.cs` (`NucleusAuthCode.ExchangeAsync`, `ExtractParam`)
- `src/Snow.Core/Auth/OoaLaunchToken.cs` (`OoaLaunchToken.RequestAsync`)
