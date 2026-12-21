# LSX answers are built in code from Origin's recorded answers, with account data fetched live

Status: Accepted

## Context
LSX responses are the same across titles; only the auth code, profile, license and crypto version differ,
and those are substituted or decided at runtime. Separate per-title sets would differ only in XML attribute
order, so Snow keeps one set. It was validated with BFH (LSX version 2) and BF4 (LSX version 3).

Titles differ in what they ask:
- BFH and BF4 send `GetGameInfo` with `version=` and no `GameInfoId`; BFV and other non-Battlelog titles
  ask for specific ids (`FREETRIAL`, `UPTODATE`, `INSTALLED_LANGUAGE`) and expect specific answers.
- Non-Battlelog titles (e.g. BFV) also send `QueryEntitlements`, `GetAllGameInfo`,
  `IsProgressiveInstallationAvailable`, `QueryOffers`, `SetDownloaderUtilization`, `QueryChunkStatus`,
  `GetPresenceVisibility`, `GetWalletBalance`, `GetSettings` and `QueryContent`. They decide ownership
  and online access from `QueryEntitlements`, so those must be the user's real entitlements.
- `RequestLicense` carries the game's `RequestTicket` and `TicketEngine`; the license (with its
  `GameToken`) is fetched live from EA's OOA endpoint for the content id announced on connect plus the
  machine hash, so no frozen per-game license blob is needed.
- The Sims 4 asks EA for the Marketplace balance with the EA user id (Nucleus `pd`) from `GetProfile`,
  and prices in that profile's country currency.
- `GetInternetConnectedState`: a game goes into offline mode when it answers `connected="0"`.
- `GetAuthCode` carries a client id; the game trades the code for a session with EA's connect/auth for
  that client id.
- Snow has no in-game overlay: answering `IS_IGO_AVAILABLE`/`IS_IGO_ENABLED` as unavailable makes games use
  their own route (e.g. a browser for checkout).
- Origin-era games show your own avatar from `GetProfile`'s `AvatarId` (a file path) and do not `QueryImage` it. `QueryImage` image ids of the form `user:<EA user id>` are a player's
  avatar. `QueryImageResponse` must use `Result="0"`; with `1`, BF4 shows no
  avatar (tested).
- `QueryPresence` lists the users asked about as leaf child elements (`<Users>id</Users>`, one or several).
  LSX presence states are ONLINE, INGAME, OFFLINE, BUSY, IDLE and JOINABLE.
- `QueryOffers` first filters by master title (`FilterMasterTitleIds`), then asks in batches by offer id
  (`FilterOffers`) without repeating the master title.

## Decision
- Every answer is built with `XElement` in `LsxResponses`, one method per answer. The fixed values (the
  `GetConfig` service list, `ENVIRONMENT=production`, the handshake's `version="10,5,30,15625"`, the
  `sender` of each fixed answer) are those of the real Origin client. They come from recorded, decrypted
  Origin traffic. Before the recorded files were removed, each code answer was checked equal to its file
  (attribute order and whitespace aside).
- Everything account-specific is asked of the host through `LsxAccount` delegates at request time (so
  tokens are always fresh): license, entitlements, identity, online state, auth code/token, presence,
  friends, images, offers and language.
- Building with `XElement` means names, tokens or licenses with `&`, `"` or `<` cannot break the XML;
  `QueryEntitlementsResponse` escapes each attribute.
- The master title id from the last `QueryOffers` is remembered per server for the batched follow-ups.
- The identity is asked of the host once per server; a failure is retried at the next request.

## Answers built from the game

- `GetAllGameInfo` and `GetGameInfo` `LANGUAGES`, `INSTALLED_VERSION`, `AVAILABLE_VERSION` and `DISPLAY_NAME` come from the installed game (version from `__Installer`, languages the install offers, Snow's display name). Canned values made FIFA/FC report "update required" and Titanfall 2 run in English only.
- `FULLGAME_PURCHASED` and `FULLGAME_RELEASED` answer `true` (NFS Heat asks), and `GetSetting LANGUAGE` answers the game's language.
- `GetVoipStatus` answers not available, `AreChunksInstalled` answers installed with the asked chunks, and `SelectStore`, `QueryAchievements`, `GrantAchievement` and `ShowIGOWindow` answer `ErrorSuccess Code="0"` (ME3 and Jedi: Fallen Order wait for an answer). Other unknown requests stay unanswered, so games that work today see no change. Each one goes into Snow's log the first time a game sends it (`LsxServer.UnknownRequest`, once per game and request name), not only with `--verbose`, with the values of attributes and elements whose names contain token, code, password, ticket, key or secret hidden. A join from the Battlefield launcher to a BF1 server sends `StartGame`, which went unseen before (2026-12-19); it is answered since ADR 0152.
- Answers built from the game use the request's `recipient` as their `sender`, as the EA app does. The fixed answers keep the `sender` Origin used.

## Consequences
- A new title that sends an unknown request gets no response; adding one is a method in `LsxResponses` plus a case.
- Failures of host delegates fall back to empty or default answers (`en_US`, user id + `US`, no friends).

## Where
- `src/Snow.LocalServer/Lsx/LsxServer.cs` (`DispatchAsync`, `OffersResponseAsync`, `IdentityAsync`, `OwnAvatarPathAsync`, `BuildQueryEntitlementsAsync`)
- `src/Snow.LocalServer/Lsx/LsxResponses.cs` (`LsxResponses`)
- `src/Snow.LocalServer/Lsx/LsxAccount.cs` (`LsxAccount`, `LsxPresence`)

`QueryFriends` lists friends sorted by name (case ignored). BF4 does not keep that order: it cuts its friends list into
pages of 31 by EA user id and sorts by name only within a page, whatever order the answer has.
