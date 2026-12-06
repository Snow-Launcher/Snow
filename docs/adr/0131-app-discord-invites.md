# Friends join a Battlefield 3, 4 or Hardline server through Discord's own invites

Status: Accepted

## Context
Snow's Discord status ([0014](0014-core-discord-rich-presence-ipc.md), [0057](0057-app-discord-bridge-and-rich-presence.md))
showed the server and a "Join server" button that opens Battlelog. Discord has its own invites: a status with a join
secret is joinable, the + in a chat sends "Invite to play", and a friend's Join hands the secret to the friend's game.
A test on 6 Dec 2026 with the Discord client showed, under BF4's entry in Discord's game list (not an app of Snow's):
- a status with party and `secrets.join` is accepted (flags 3, joinable) and the invite arrives as a game invite;
- Discord refuses a status that has both a secret and buttons ("secrets cannot currently be sent with buttons");
- "Start game" on an invite opens `discord-<application id>://` with only `:///`; the secret is not in the link.

## Decision
- Only Battlefield 3, 4 and Hardline are joinable: Snow can start them onto a server. Newer games have no such way in
  (BF1, BFV: in-game browser and EA's invites; 2042, BF6, Apex: matchmaking), and VU sets its own status.
- While you play on a server and share it (`ShareServer`), the status carries `snow://<game>/join/<server guid>` as
  join secret and the party (players/max). It then has no "Join server" button, since Discord takes only one of them.
  Without player counts there is no party, so no secret and the button stays.
- The app registers itself for `discord-<id>://` of those three games when the Discord status is on, under the
  current user, and leaves the scheme alone if it already opens another program. `snow uninstall` removes it.
- A `discord-<id>://` link (at start, or forwarded to the running app) opens Discord's IPC as that game, subscribes to
  `ACTIVITY_JOIN` and waits 5 s for the secret, while the join panel shows "Checking Discord for a server". A secret is used only if it is a join link for that same game; any
  password in it is dropped. Then it joins like a `snow://` link. Without a secret Snow starts the game.
- `DiscordIpc` reads in the background, matches answers by nonce and raises Discord's events.

## Consequences
- Tested 6 Dec 2026: an invite shows the server and players (4/10). When the server changes, in the game's browser or
  through Snow (which restarts the game), the status follows and Discord ends the old invite, so nobody lands on the
  server you left; a new invite is needed.
- Friends without Snow lose the Battlelog button while the status is joinable; their Join does nothing.
- The friend's side of a join is untested until a second Discord account is at hand.
- "Ask to Join" requests are not handled yet; invites sent with + are.
- Vesktop's arRPC likely doesn't do invites.

## Where
- `src/Snow.App/DiscordJoins.cs`, `src/Snow.App/DiscordPresence.cs` (`JoinSecret`), `src/Snow.App/Host/DiscordStatusUpdater.cs`
- `src/Snow.Core/Platform/DiscordIpc.cs`, `src/Snow.Core/Platform/DiscordLaunchScheme.cs`
- `src/Snow.Gui/Services/SnowLinkHandler.cs`, `src/Snow.Gui/Program.cs`, `src/Snow.Gui/App.axaml.cs`
