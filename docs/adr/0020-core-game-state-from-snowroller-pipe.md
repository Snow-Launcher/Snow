# A game session is watched through its snowroller state pipe and its process

Status: Accepted

## Context
Frostbite games publish their state on a named pipe (`venice_snowroller` for BF3), which Battlelog's state stream
relays. The game does not keep one pipe for its lifetime: it closes and recreates it across a session (notably the
boot to online-session transition, and on relaunch). A warm, cached relaunch goes through its states
(NotLoggedIn, Connecting, GameLoading, Game) within a second. Frames match EA's own reader: a 4-byte header, a key
length byte at offset 4, the key from offset 5, a value length byte after the key, the value one byte later; a message
is `7 + keyLen + valLen` bytes. One read can carry several messages or a partial one. Under Wine the pipe lives inside
wineserver, which a native process cannot open (.NET's `NamedPipeClientStream` is a Unix socket there).

## Decision
- Start connecting to the pipe at once, in parallel with waiting for the process, so no early states are missed
  (this fixed "states missing on the second join").
- Reconnect whenever the pipe drops while the process is alive; stop only when cancelled or once attached and the
  process is gone. Before the first attach, keep retrying quietly; warn once if the process runs but the pipe refuses.
- Parse only the bytes a read delivered, message by message, leaving an incomplete trailer.
- Under Wine, say once that the pipe is unreachable and track the process only.

## Consequences
- On Linux, Battlelog's state stream gets no in-game states from the pipe.

## Where
- `src/Snow.Core/Game/GameWatcher.cs` (`GameWatcher`)
- `src/Snow.Core/Game/GameProfile.cs` (`PipeName`, `BattlelogTag`)
