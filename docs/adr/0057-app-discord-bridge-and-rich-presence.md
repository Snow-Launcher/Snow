# Discord Rich Presence runs under Discord's own game applications, and Wine games reach Discord through a bridge

Status: Accepted

## Context
Games with their own Discord SDK (Venice Unleashed, Apex Legends) look for Discord's Windows named pipe. Under Wine a
game cannot open Unix sockets, so on Linux it cannot reach Discord. Discord keeps one activity per process and per
application; some clients (Vesktop) show only one game at a time, the first that connected. Discord accepts 2 to 128
characters per activity line. Discord publishes a list of detectable games (used by the Discord app and arRPC) that maps
executables to application ids, so a status can read "Playing Battlefield 3" with the game's icon.

## Decision
- Snow ships a small Windows program, the bridge (`tools/discord-bridge/bridge.c`), built with MinGW when
  `x86_64-w64-mingw32-gcc` is installed on Linux and embedded as `Snow.App.snow-discord-bridge.exe`. Without MinGW Snow
  builds without the bridge (Windows doesn't need it).
- The bridge runs in the game's Wine prefix and offers the Windows pipe. It connects to Snow on a loopback port and must
  send a key, as one line within 5 seconds, that only it knows; anyone else is dropped. Snow joins each connection to
  Discord's Unix socket; either side ending ends both. A bridge left from an earlier Snow holds the pipe but points at
  that Snow's port, so it is ended first. The bridge exits after a few idle minutes. `SNOW_DISCORD_TRACE=1` logs the
  traffic to stderr.
- Snow's own presence uses Discord's application for the game, looked up by executable name ("bf3.exe") in Discord's
  detectable list (Windows executables only), cached a week in `LocalAppData/Snow/discord-games.json`.
- One IPC connection per game application, so BF3 and BF4 can show side by side. Because clients show one game, only
  the latest started game is shown; when it ends, the other returns with its own start time.
- Games with their own Rich Presence are left alone. VU's own application is "Venice Unleashed" (seen in its SDK
  handshake); without the bridge, Snow shows VU's status itself under Battlefield 3's application, labelled as VU.
- The first line is the server, the second the mode and map from the server list (the game's own text only when the
  list does not say, for the campaign). The "Join server" button links the server's Battlelog page. Map, mode and
  players are re-read from bflist every 60 seconds.
- Updates come from game changes and from the 60-second refresh, so two can overlap. The server lookup runs first,
  outside any lock; then one update at a time reads the current games and sends them. A refresh that started while the
  game was running and finishes after it closed therefore sends "nothing playing", not the stale game, and Discord
  doesn't keep showing a game that has ended.

## Consequences
VU's Rich Presence works on Linux as on Windows. Builds without MinGW silently lose the bridge.

## Where
- `src/Snow.App/DiscordBridge.cs` (`DiscordBridge`), `src/Snow.App/Snow.App.csproj` (`SnowDiscordBridge` target)
- `src/Snow.App/DiscordPresence.cs` (`DiscordPresence`, `DiscordGames`)
- `src/Snow.App/Host/DiscordStatusUpdater.cs` (`DiscordStatusUpdater`)
- `src/Snow.App/Launch/VuLauncher.cs`
