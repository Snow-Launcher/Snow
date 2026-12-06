# Discord Rich Presence talks Discord's local IPC directly

Status: Accepted

## Context
Discord's local RPC is a Unix socket (Linux) or named pipe (Windows) called `discord-ipc-0` to `discord-ipc-9`,
carrying frames of `[opcode int32 LE][length int32 LE][JSON]` (0 handshake, 1 frame, 2 close). The handshake names the
application the status is shown as and is answered with `READY`. `SET_ACTIVITY` takes a `pid`: activities are per
process, so two games are two activities. Every command is answered; an unread answer backs up the stream. On Linux
the socket is in `XDG_RUNTIME_DIR` (or `TMPDIR`/`TMP`/`TEMP`/`/tmp`), or inside a Flatpak's (`app/<id>`,
`.flatpak/<id>/xdg-run` for the official Discord, Canary, Vesktop, ArmCord) or Snap's (`snap.discord`) runtime folder.
arRPC (Vesktop and similar) speaks the same protocol.

## Decision
Implement the protocol directly (no library): try each endpoint, handshake with a 5 s timeout, send `SET_ACTIVITY`
with the game's pid, and read every answer (an `ERROR` event says why, e.g. a bad button).

## Where
- `src/Snow.Core/Platform/DiscordIpc.cs` (`DiscordIpc`)
