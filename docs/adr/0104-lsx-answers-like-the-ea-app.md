# 0104 — LSX answers the way the current EA app does

## Status

Accepted.

## Context

Snow's LSX server followed the old Origin client: its GetConfig split the
services between `EbisuSDK`, `XMPP`, `Commerce`, `Utility`, `EALS` and `PI`,
answers came from those senders, and GetProfile gave the player's avatar as a
file path. BFV never showed the player's own avatar with Snow. A probe that
asked the EA app (13.836) every question BFV asks showed that it lists every
facility under `EbisuSDK`, answers everything as `EbisuSDK`, gives
`AvatarId="user:<id>"` plus `IsSteamSubscriber`, `PlatformUserId` and
`PlatformDisplayName`, marks friends with `Platform="EA"`, and answers a
presence question about an unknown user with an `UNKNOWN` placeholder.
The probe also showed that Snow didn't recognise BFV, which identifies itself
by offer id (`Origin.OFR.50.0004346`), so it answered GetAllGameInfo and
GetGameInfo with version 0, no name and Snow's general language.

## Decision

- GetConfig lists the EA app's 28 facilities, all under `EbisuSDK`.
- Every response carries the sender the game addressed (the request's
  `recipient`).
- GetProfile gives `user:<id>` as AvatarId and the EA app's extra attributes;
  Snow fetches the 208 and 416 pictures in the background so QueryImage
  answers at once.
- Friends carry `Platform="EA"`; presence questions about users who aren't
  friends get the placeholder.
- Game questions find the game by content id, by offer id, or through the
  saved catalog, as the license step already did; languages are sorted.
- `EntitlementSource` stays `ORIGIN` even for Steam copies, though the EA app
  says `STEAM`: Snow launches them as EA purchases (ADR 0100 amendment), and
  the Steam markers are what make a game start the EA app.
