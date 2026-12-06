# 0108 — Presence goes over EA's gRPC presence service, not RTM

## Status

Accepted. Supersedes 0043.

## Context

RTM (0043) still accepts logins and subscriptions, but every friend comes back
Offline: the current EA app (13.x) no longer publishes presence there. It uses
the EADP SDK's gRPC service `eadp.social.presence.v1.PresenceService` at
`https://api.k.social.ea.com`. EADesktop.exe carries no .proto descriptors; the
messages were recovered from its generated parse, serialize and debug-print
functions and confirmed against the live service:

- Requests are plain gRPC over HTTP/2 (5-byte frame, `application/grpc`,
  `te: trailers`) with `authorization: Bearer <token>`; the JUNO_PC_CLIENT
  access token Snow already has is accepted. The EA app also sends
  `X-Call-Sequence`.
- `CreatePresenceSession { clientInfo = 1 }` answers `{ presenceSessionId = 1,
  presenceSessionToken = 2 { token = 1 bytes } }`. ClientInfo is
  `{ playerNetworkId = 1 {id}, productId = 2 {id}, devicePlatformId = 3 {id},
  locale = 4, timeZoneOffset = 5 }`; the server fills network "EA", the EA app's
  product id and "PC" from the token when they are left out.
- `ConnectToPresenceSession { token = 1, presence = 2 PresenceUpdate }` is a
  server stream of `{ presenceNotification = 1 }`. After
  `SubscribeToFriendsPresence { token = 1 }` (or `SubscribeToPlayerPresence
  { token = 1, targetPlayerId = 2 {id} }`) it carries the current state of every
  friend who has presence data, then every change. Friends who never used the
  new service send nothing. `GetFriendsPresence` with a token fails; the EA app
  doesn't use it.
- PresenceNotification: `playerId = 1 {id}` (Snow's pd) or `personaId = 5`,
  `playerOnline = 2`, `lastSeenOnline = 3`, `sessionNotification = 4`. One
  notification describes one session: `{ presenceSessionId = 1, online = 2,
  updateTimestamp = 3, client = 4 ClientInfo, activityDescription = 5,
  activityDetails = 6, properties = 7 map<string, Value>, ... updated = 13 }`.
- PresenceUpdate: `appearOffline = 1, properties = 2 map<string, Value>,
  activityDescription = 3, activityDetails = 4, gameJoinTokens = 5,
  lookingForMore = 6, joinable = 7, inputTypes = 8`. Value:
  `stringValue = 1, localizedStringValue = 2, integerValue = 3, floatValue = 4,
  timestampValue = 5, durationValue = 6`. `UpdatePresenceSession { token = 1,
  presenceUpdate = 2 }` replaces the whole presence.
- The EA app's status is in properties: `ea_app.presenceAvailability` (1 online,
  3 away, as the EA app shows them), `ea_app.presenceIsInvisible`, and while
  playing `ea_app.gameTitle`, `ea_app.productId`, `ea_app.richPresence`,
  `ea_app.gamePresence`, `ea_app.multiplayerId`, `ea_app.isJoinable`. The
  service keeps keys it doesn't know and passes them to subscribers.
- `DeletePresenceSession { token = 1 }` ends a session.

## Decision

`PresenceClient` speaks this protocol with `HttpClient` and the existing small
protobuf codec, without gRPC packages. One client is one session: create,
open the stream with the current presence, subscribe, and delete the session
when disposed. A stream that ends is reopened with the same token and the
subscriptions are sent again; NOT_FOUND, PERMISSION_DENIED, UNAUTHENTICATED or
three streams shorter than 30 seconds in a row end the client, and the caller's
loop starts a new session with its 10 s to 5 min backoff. When sending the
subscriptions again fails, the reopened stream is cancelled and awaited, and
the attempt counts as a short stream, so the client tries again instead of
ending with a stream nobody reads.

A notification that doesn't parse is skipped and logged (`NoticeSkipped`); the
stream goes on. The protobuf reader checks every field length against what is
left of the message in 64-bit arithmetic, including fixed 32- and 64-bit
fields, and throws `InvalidDataException` for one that runs past the end. A
timestamp outside what `DateTimeOffset` holds reads as unknown
(`DateTimeOffset.MinValue`) instead of throwing, and nanoseconds are clamped to
one second.

`PresenceTracker` keeps each friend's open sessions and reports one
`FriendPresence` per friend: offline without an open visible session, otherwise
the session with a game, then the one not away, then the newest. Away is
availability 3; any other value is online.

Snow publishes the EA app's own properties (availability, invisible, and while
playing gameTitle, productId as the offer id and richPresence) so the EA app
shows Snow users like its own. Invisible sets `appearOffline` and shares no
game. The Snow-to-Snow server block (the old RTM custom data JSON) goes in a
`snow.play` property; RTM is no longer used at all.

`snow friends online` opens an invisible session unless `--playing` is given,
waits until notifications stop for 1.5 s (at most 8 s), and counts friends
without one as offline.

## Consequences

- Friends on the EA app show up online, away and in game again; Snow users
  appear to them through a session of the EA app's product.
- Snow's session is separate from the EA app's: with both running, friends see
  whichever is more telling, and Snow's Invisible doesn't hide the EA app.
- Unverified: availability values other than 1 and 3, how a game's own SDK
  session looks, and whether the EA app shows Snow's game title the same way as
  its own.
- Field numbers are EA's and can change without notice.

## Where

- `src/Snow.Content/Social/Presence/PresenceClient.cs`
- `src/Snow.Content/Social/Presence/PresenceMessages.cs` (`PresenceMessages`, `PresenceTracker`)
- `src/Snow.Content/Social/Presence/Protobuf.cs` (`ProtoReader`)
- `src/Snow.Content/Social/Presence/PresenceModels.cs` (`SnowPlayData`)
- `src/Snow.Content/Social/Presence/GameClientNames.cs`
- `src/Snow.App/Host/PresenceConnection.cs`, `src/Snow.App/FriendsHub.cs` (`PresenceSession`)
- `tests/Snow.Core.Tests/PresenceMessagesTests.cs`, `tests/Snow.Core.Tests/PresenceClientTests.cs`

## Amendment: game sessions from consoles and games

Games open their own presence session next to the EA app's, e.g. Battlefield 6
on PS5: client info network `PSN`, client id `5lkt`, platform `PS5`; field 5 is
the game's status line ("Iberische Offensive - Vorherrschaft"), field 6 its
detail ("Mittlere Spielphase - [7/16]"), and the properties carry game-specific
data (`customData` JSON, `photon_*`) but no game name. Snow counts a non-EA
session with a status line or a known client id as playing, names the game from
its client id (see the next amendment) or "A game",
and adds the platform when it isn't PC. The "is playing" notification keys on
the game's name, not its changing status line.

## Amendment: game names from EA's product catalog

The EA app names such a session by asking
`/eadp.crossplaycontentmart.v1.CrossplayContentMartService/GetProduct` on the
same host with `{1 productId {1 clientId}, 2 locale}`. The answer holds
`{1 {1 displayName "Battlefield™ 6", 2 assets (logos)}, 2 {1 catalogData {1
mdmMasterTitleId}}}`. Snow does the same: the first time a non-EA session with
an unknown client id arrives, `PresenceClient` makes one GetProduct call (none
while EaBlock pauses EA calls, and at most one per client id per run, even if it
fails). It strips ™/® from the name and keeps it in memory and in
`%LOCALAPPDATA%\Snow\game-clients.json` (`GameClientNames`), so it never asks
again. Snow has no built-in names: until the lookup has answered once, such a
friend shows as "A game on PS5".

The locale Snow sends in `CreatePresenceSession` and `GetProduct` is the language
setting (`language`, e.g. `en_US` sent as `en-US`), because EA writes friends'
status texts ("Main menu") and game names in that language. Only without a setting
is it Windows' display language.
