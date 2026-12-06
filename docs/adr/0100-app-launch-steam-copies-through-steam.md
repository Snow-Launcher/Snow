# 0100 — Launch Steam copies through Steam, by a setting

## Status

Accepted.

## Context

Some EA games are also sold on Steam (The Sims 4, Battlefield V, …). A Steam copy
carries a `steam_appid.txt` in its install folder, and its executable runs the
Steamworks ownership check on startup. Snow's direct launch passes the Steam app
id to the game (`EAExternalSource=STEAM`), but the game still calls
`SteamAPI_Init`, which fails when Steam is not running — so a direct, EA-app-free
launch of a Steam copy quits, or 404s on an EA license it was never granted
(the entitlement lives on Steam, not as a standalone OOA license).

Launching the game through Steam (`steam://rungameid/<appid>`) lets Steam do the
ownership check it expects, while Snow still hosts LSX for EA-side services.

## Decision

Whether a Steam copy launches through Steam is a setting.

- Global default `SteamLaunch` (Settings → General, "Launch Steam copies through
  Steam"), default **on**.
- Per game, a game's page shows "Launch via Steam" with Default / Through Steam /
  Direct, stored in `SteamLaunchGames` (game id → bool). Default follows the
  global setting. The control appears only for a copy that has `steam_appid.txt`.
- `DirectLauncher` routes through Steam only when the game has a Steam app id, no
  specific launch profile was chosen, and the effective setting is on. Otherwise
  it launches directly as before (still passing the Steam app id in the EA
  environment).

The game folder is never modified; detection is read-only
(`steam_appid.txt` presence), and the launch is a `steam://` hand-off.

## Consequences

- A Steam copy works out of the box (through Steam) without the EA app.
- A user who wants a Steam-free, EA-licensed direct launch can set the game to
  Direct — it then needs a valid EA license path (and Steam running, if the game
  hard-requires `SteamAPI_Init`).
- Only Windows routes through Steam; under Wine the direct path is unchanged.

## Amendment — Steam copies start as EA launches

The launch environment no longer marks a Steam copy as Steam's
(`EAExternalSource`/`EAEntitlementSource`/`EALaunchOwner = STEAM`, `SteamAppId`,
`SteamGameId`, `EASteamProxyIpcPort`). Given a correct Steam app id, Battlefield V
started the EA app itself (`EADesktop.exe` as a child of `bfv.exe`); launches had
only stayed EA-app-free because `steam_appid.txt` ends in `\n\0` and the id
reached the game garbled. Snow now starts every
game as an EA launch; the Steam app id is still read (trimmed of the NUL) to
route a launch through Steam and to recognise steam2ea:// links (ADR 0102).
Steam's Play button, Snow's link handler, and Snow's direct launch then start
Battlefield V without the EA app.

Later amendment: the game still gets `SteamAppId` and `SteamGameId`, so Steam
sees it running and shows the player as in-game. Only the "Steam owns this"
markers (`EAExternalSource`/`EAEntitlementSource`/`EALaunchOwner` = STEAM and
the Steam proxy port) made BFV start the EA app; those stay EA.
