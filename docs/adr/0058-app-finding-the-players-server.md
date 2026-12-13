# The server you play on is found from Battlelog, bflist.io and VU's console when the game does not say

Status: Accepted

## Context
After a launch from the Battlelog site, and for Venice Unleashed, Snow does not know the server. Battlelog marks the
player on the server within seconds (the Battlelog page's launch bar waits for that where the game's pipe is
unreadable), through the profile's `playingMp`; it keeps only one such status per player, so it may show another game's
server, and it is sometimes not told at all. bflist.io lists players but takes a minute or more. VU prints
"Connecting to VU server with ID *<id>* at *<ip:port>*." and then "Connecting to frostbite server at <ip:port>." when it
joins (also when switching servers), and "Unloading VeniceEXT module 'vu'." when it leaves. With BF3 and BF4 running at
once, only one is actually played. Under Wine a process name can be cut to "C:\Program Fi..." (BF4 restarted by a
Battlelog join).

## Decision
- After a multiplayer start (from the Battlelog site, or Snow's own Play, links and Discord), Battlelog is polled every 4 seconds and bflist every 20 seconds for three minutes, then
  bflist once a minute for as long as the game runs, so a server joined later in the game's own browser, or a switch
  to another server, is found too. Only a different server is reported; a miss never clears the known one. One search
  runs per game at a time. A Battlelog status older than the launch (minus 5 s) is ignored unless the game
  ran before Snow followed it; then bflist is asked at once too.
- VU's console is read (both streams to the end, so VU never blocks on a full pipe) to learn the server id and address;
  bflist's VU list gives its name. The console names the id first and the address a second later, so until then the
  name comes from the favorites and recent servers. "Joined" is only shown once the name is known, never with the id, and the
  recent list gets the name too.
- With several games running, every 45 seconds the player's soldier is looked up on bflist in each; the game whose
  score, kills or deaths moved becomes the main game. If any running game cannot be read there (private server, VU), the
  latest started stays the main game.
- On Linux a game's process is found by its command line, not its process name.
- Game tracking waits a 15-second grace period for a game to appear and restarts it when the same game starts again (a
  join restarts BF4), so the gap does not end "Playing".

## Consequences
Status and Discord show the right server within seconds in most cases, at the cost of periodic requests to Battlelog
and bflist while playing.

## Where
- `src/Snow.App/Host/OwnServerFinder.cs`, `src/Snow.App/Host/ActiveGameWatcher.cs`, `src/Snow.App/Host/GameTracker.cs`
- `src/Snow.App/Host/DiscordStatusUpdater.cs` (`DiscordStatusUpdater.GamePid`)
- `src/Snow.App/Launch/VuLauncher.cs` (`VuLauncher.FollowOutputAsync`)
- `src/Snow.App/ServerBrowser.cs` (`ServerBrowser.WaitOnServerAsync`)
