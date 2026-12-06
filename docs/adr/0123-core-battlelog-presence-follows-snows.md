# Battlelog shows you online or offline the way Snow's presence says

Status: Accepted

## Context
Battlelog keeps its own presence (`presenceStates`, a bit set: ONLINE_WEB 1, ONLINE_GAME 8, ONLINE_ORIGIN 16,
PLAYING_MP 256, INVISIBLE_WEB 16777216 and more, listed in the page's `staticContext.userPresenceStates`). Origin used to
set ONLINE_ORIGIN. The EA app sets nothing, and neither does an RTM login or EA's presence service. So, apart from a
running game, a player only shows online while a signed-in Battlelog tab is open.

The tab does this through beaconpush, a SockJS service at `beaconpush.battlelog.com`:
- The page's `globalContext.pushConnections[0]` gives the address, user id and token. `pushOperator` is the operator.
- The client sends `["handshake-request",{operatorId,userId,token,clientVersion}]`.
- After `handshake-accept`, it sends `["set-subscriptions-request",{subscriptions:["web"]}]`.

Each message is JSON-stringified inside a SockJS array frame. Without the `web` channel the handshake changes nothing.
The connection alone is not enough: Battlelog counts the web session as online only while it is active. The site asks
`/{section}/comcenter/checkIdle/` every `staticContext.idleTimeout` seconds (600), and after an `IDLE` answer it calls
`/{section}/comcenter/setActive/` on the next mouse move. Tested 2026-12-04: a connected session stayed at 0 through the
connection, a full page load and `initComcenter`, and turned ONLINE_WEB two seconds after `setActive`. `setActive`
without a connection changed nothing. A record keeps its last value after the connection closes; closing the tab
leaves the player online. Only a logout (`/{section}/session/logout/`, where `/sso/logout` forwards) sets 0, and it
does so for the account, whichever session logs out.

Battlelog's own "appear offline" is the profile setting "Allow people to see that I'm playing"
(`profile-edit-invisiblemode`). There is no single call to turn it off; only saving the whole profile form
(`/{section}/profile/update/`, posted as the page's form) does. The site serializes the form normally, except that
sound boxes left unticked are sent as `mutedSounds[]`. `/{section}/profile/turnVisible/` turns it back on.

## Decision
- While Snow's presence is Online or Away, Snow keeps a beaconpush connection with the `web` channel for the active
  account. It reconnects with backoff when the connection drops, and on an account switch, because the host restarts.
  If Battlelog's presence setting is off, Snow turns it back on once when it connects.
- Right after connecting, and every 2 minutes while presence is Online, Snow calls `checkIdle` and, on `IDLE`,
  `setActive`, the same pair the site uses. The idle flag belongs to the account, not the session: Battlelog sets
  ONLINE_WEB only when `setActive` turns an idle account active while a connection is open. An account turns idle 10
  minutes after its last `setActive`. A logout sets the account offline but leaves it active, so after a logout
  elsewhere Snow brings the player back online within about 12 minutes. A fresh sign-in doesn't help; it sees the
  same flag. When presence is Away, Snow keeps checking until one `setActive` succeeds, then keeps calling only
  `checkIdle` every 2 minutes. Battlelog sets AWAY_WEB (65536, shown as "Away" in its friend list) when `checkIdle`
  finds the account idle; just going idle without that call sets nothing (STTL stayed at 1 for 20 minutes). With the
  calls, STTL went from 1 to 65537 ten minutes after its last `setActive` (2026-12-05), so Away shows on Battlelog
  about 10 minutes after switching. Battlelog's own page does the same and calls `setActive` on the next mouse move.
- When Snow stops showing the player online (presence Invisible or Off, an account switch, Snow quitting), it logs
  out its own Battlelog session, so Battlelog shows the player offline. The connection is closed with a close frame.
- When presence is Invisible, Snow closes the connection and turns Battlelog's presence setting off. It reads the
  profile form, posts it with only that box unticked, reads it again, and warns if any other field changed.
- When presence is Off, Snow leaves Battlelog alone.
- This only runs when a Battlelog game (BF3, BF4, Hardline) is in the library; the first one names the section.

## Consequences
- Snow's logout sets the account offline even if a Battlelog tab is still open; the tab shows online again on its
  next `setActive`.
- The app treats SIGTERM (`kill`, logging out of the desktop, shutting down) as Quit, so the logout runs. Only a hard
  kill (SIGKILL, a crash) skips it, and Battlelog then keeps showing the player online.
- Restarting Snow right after quitting shows the player offline for up to about 12 minutes: the logout leaves the
  account active, and Battlelog only sets ONLINE_WEB again after it goes idle.
- While Battlelog presence is off, Snow can't read your own server from Battlelog. It falls back to the server-list
  lookup, and friends can't follow you through Battlelog. Snow-to-Snow presence still carries the server.
- Choosing Invisible in Snow changes a setting on the Battlelog account, which other devices see too. Choosing Online
  again turns it back on.
- Depends on Battlelog's page JSON, the profile form's markup and the beaconpush protocol, none of them documented.

## Where
- `src/Snow.Core/Battlelog/BeaconPush.cs` (`BeaconPush`)
- `src/Snow.Core/Battlelog/ProfileForm.cs` (`ProfileForm`)
- `src/Snow.Core/Battlelog/BattlelogVisibility.cs` (`BattlelogVisibility`)
- `src/Snow.App/Host/BattlelogPresenceLink.cs` (`BattlelogPresenceLink`)
- `src/Snow.App/SnowHost.cs` (`Start`, `SetPresenceAsync`)
