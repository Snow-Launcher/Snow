# Presence goes over EA's RTM service, spoken directly with a hand-written protobuf codec

Status: Superseded by 0108 (RTM no longer carries the EA app's presence)

## Context
EA serves presence (online, away, in a game, and the user's own status) over its real-time messaging (RTM) service,
not over SAL. The EA app opens a TLS connection to `rtm.tnt-ea.com:9000`. The protocol (eadp.rtm, as the EA app's
frontend defines it):
- Each frame is a 4-byte big-endian length followed by a protobuf `Communication { v1: CommunicationV1 { requestId,
  body } }`. Body cases used: PresenceSubscribe 2, PresenceUpdate 5, Presence 7, Error 13, Success 15, Heartbeat 20,
  LoginRequestV3 46, SessionCleanup 49.
- Requests carry an id that the response echoes; messages without one are pushes, such as a friend's presence
  changing. The EA app forms ids as `c-<index>-<unix seconds>-<unix seconds>`.
- Login sends the access token, reconnect=false, heartbeat=false, user type Nucleus (2), product `origin`, platform PC
  (3) and the client version, which other clients can see. The login answer (`Success.loginV3Response = 3 { sessionKey
  = 1, connectedSessions = 2 }`, or `Error.loginError = 7 { connectedSessions = 1 }`) lists the account's other
  sessions (the EA app on another PC, the web), which can be ended with SessionCleanup as the EA app does for its own
  stale PC sessions.
- After a subscribe, RTM pushes each subscribed player's current state, then every change. The connection is kept
  alive with heartbeats; the heartbeat body is an empty message, and an empty nested message still selects its oneof
  case, so it must be written. In proto3 an empty string is the default and is not sent.
- Rich presence carries a free-text status (EA does not check it) and a JSON custom-data string. All EA clients read
  `gameProductId` (the offer id) from it. Basic presence values: 0 None, 1 Unknown, 2 Offline, 3 Online,
  4 DoNotDisturb, 5 Away, 6 Invisible, 7 Custom. A presence also says which client reported it ("Client" /
  "LegacyClient" for the EA app and Origin, others for web and mobile).

## Decision
- `RtmClient` speaks this protocol directly: connect and log in, subscribe to friends' pds, send a heartbeat every
  15 seconds, wait up to 20 seconds for a response, and raise `PresenceReceived` for pushes and `Disconnected` with a
  reason. The read and heartbeat loops run until the client is disposed, not on the connect call's token.
- `ProtoWriter`/`ProtoField` implement just enough protobuf (varints, strings, bools, nested messages; wire types 0 and
  2; fixed-width fields are skipped when reading) so Snow needs no protobuf package or generated code for a dozen small
  messages. Nested messages are always written, even when empty.
- Snow shares the server a Snow user is on through the custom data: `{"gameProductId":..,"version":1,"snow":{"game",
  "server","name","persona"}}`. EA's clients ignore the `snow` block; for Snow friends it covers what nothing else says:
  a Venice Unleashed server, a password-protected server bflist does not list, and the persona id needed to join the
  friend's squad on a Battlelog game.
- The rich-presence text is shown as-is; "in game" means a presence names an offer id, not just text.
- `SNOW_RTM_DEBUG=1` logs every frame to stderr, except the login request, which carries the access token.

## Consequences
- Snow appears to friends like an EA client, including its own status and game.
- Field numbers are EA's and can change without notice; there is no schema file to update.

## Where
- `src/Snow.Content/Social/Rtm/RtmClient.cs` (`ConnectAsync`, `SubscribeAsync`, `SetPresenceAsync`, `EndSessionAsync`,
  `NextId`, `HeartbeatLoopAsync`)
- `src/Snow.Content/Social/Rtm/RtmMessages.cs` (`Login`, `Update`, `CustomData`, `ReadSnowPlay`, `ReadLogin`)
- `src/Snow.Content/Social/Rtm/Protobuf.cs`
- `src/Snow.Cli/Commands/FriendsCommands.cs` (`FriendsPresenceAsync`)
