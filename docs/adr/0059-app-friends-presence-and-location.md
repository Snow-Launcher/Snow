# Friends' presence and whereabouts come from EA presence first, then Battlelog, then bflist.io

Status: Accepted

## Context
EA's presence service may report a friend from several clients at once (EA app or Origin, web, phone). The status text a
friend or their game sets is not checked by EA. EA's player search can come back empty for every name; the exact EA ID
still finds the player through EA's identity service, but EA throttles that lookup with HTTP 429. Battlelog's friend list
for a game section (`context.friendscomcenter[]`) carries `username`, `gravatarMd5` and, while playing there,
`presence.playingMp { serverGuid, serverName, personaId }`, also for password-protected servers. Soldier names usually
match the EA name. bflist.io is the only other source for Venice Unleashed. The presence reports right after
subscribing describe who is already playing.

## Decision
- The EA app's (or Origin's) report wins over the web's or the phone's. Status text is shown as-is, after
  "away · "/"busy · " when applicable.
- Friend requests and blocks match the exact name (id, name, unique name or nickname) so a fuzzy hit never targets the
  wrong person. When search is empty, the exact EA ID lookup is tried; while it is throttled (429) Snow throws instead
  of claiming nobody exists. A request already pending is not sent again.
- A friend's server is found from their own Snow status first (it carries the server, even a VU or password-protected
  one), then Battlelog's friend list for BF3/BF4/Hardline (all three sections if their presence names none), then bflist
  by their EA name and nickname. Each Battlelog section is asked on its own: one that fails (an HTTP error, a page
  that doesn't parse) is reported and skipped, and the others are still searched.
- Friends' Gravatar hashes are read from Battlelog's friend list in one request, for a picture when the EA avatar is the
  default.
- The user's status reads "Battlefield 4 · <server name>" (™/® stripped); the game's own text wins over the server name.
  The joinable server itself goes only into Snow's own presence block, and only when sharing is on (never the password).
  Rich status is keyed by the game's offer id, since the text changes every map.
- The presence connection reconnects after a pause starting at 10 seconds and doubling up to 5 minutes. Switching the
  presence mode and stopping take turns: a quick Off then On waits for the old connection to end before the new one
  starts, so the next Off stops the connection that is actually running.
- "Friend started playing" notifications fire only when a status changes into a game, not for the first reports after
  connecting, and once per play session: a friend counts as still playing until they have been out of every game for an
  hour, and a friend is announced at most once every three hours. A Battlefield join restarts the game, and Battlefield 6
  drops the in-game status between matches, so a shorter window (it was 15 minutes) announced the same two friends every
  ten minutes all evening.

## Consequences
Friends can be joined even on passworded and VU servers when they also use Snow. Several sources mean several requests
per lookup.

## Where
- `src/Snow.App/FriendsHub.cs` (`FriendsHub`, `PresenceBook`)
- `src/Snow.App/FriendLocator.cs` (`FriendLocator`), `src/Snow.App/Host/PresenceConnection.cs` (`PresenceConnection`)
- `src/Snow.App/FriendLocator.cs` (`FriendLocator`)
- `src/Snow.App/Host/PresenceConnection.cs`, `src/Snow.App/Notifications.cs` (`FriendPlayingWatch`)
