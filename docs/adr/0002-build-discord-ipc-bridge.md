# A small Windows bridge lets games under Wine reach Discord on Linux

Status: Accepted

## Context
Games with their own Discord Rich Presence (Venice Unleashed, through Discord's Game SDK) look for Discord
on the Windows named pipe `\\.\pipe\discord-ipc-0`. Under Wine that pipe does not exist: Discord runs on
Linux and listens on a Unix socket (`$XDG_RUNTIME_DIR/discord-ipc-0`), which Wine's Winsock cannot open
(no `AF_UNIX`). Discord's protocol needs nothing but the bytes passed through unchanged.

## Decision
- `snow-discord-bridge.exe <port> <key>` runs inside Wine, offers the pipe, and joins every pipe client to
  Snow over a local TCP port; Snow (native) passes the bytes on to Discord's socket, unchanged both ways.
- Each TCP connection starts with Snow's key on one line, so only the bridge Snow started can use the port.
- It exits at once if the pipe already exists (another bridge, or a Discord inside Wine; created with
  `FILE_FLAG_FIRST_PIPE_INSTANCE`), and by itself when idle: 5 minutes before any client, 2 minutes after
  the last client.
- Each client uses two threads (socket to pipe, pipe to socket); `CancelIoEx` on the pipe ends the other
  direction's pending read when one side closes.
- Build: `x86_64-w64-mingw32-gcc -O2 -s -o snow-discord-bridge.exe bridge.c -lws2_32`. The built exe is
  embedded into Snow.App.

## Consequences
- The bridge is a prebuilt binary in the repository; changing `bridge.c` needs a MinGW rebuild.
- The local port is protected only by the key.

## Where
- `tools/discord-bridge/bridge.c`
- `src/Snow.App/DiscordBridge.cs`
