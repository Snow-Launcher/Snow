# A Venice Unleashed server and client run side by side

Status: Accepted

## Context
Venice Unleashed's dedicated server is the same `vu.exe` as the client, started with `-server`. Mod authors run both on
one PC. Snow counted every `vu.exe` except the crash handler as the game, so with a server running it refused to start
the client, showed "Playing Venice Unleashed", and Stop would have closed the server too. On Windows Snow didn't read
command lines at all, so it couldn't tell a client, a server and a crash handler apart.

## Decision
- `VeniceUnleashed.RoleOf` tells a client, a server (`-server`) and a crash handler (`-crashserver`) apart by the command
  line. A process whose command line can't be read counts as a client.
- `VeniceUnleashed.IsRunning` means the client. Only a second client or a second server is refused.
- On Windows the command line comes from `NtQueryInformationProcess` with class 60, which needs only the limited query
  right Snow already uses for image paths.
- Under umu the second one starts with `PROTON_VERB=runinprefix`, because Proton's default waits until every Wine
  process in the prefix has exited. The check for other programs in the prefix is skipped then.
- A server isn't followed as a game: no "Playing" status, no Discord bridge. Its output is still read, so its pipe
  can't fill up.
- Stop closes the client and leaves servers alone. Installing or repairing VU waits for both.

## Consequences
- Snow's app has no button to stop a server; it's closed in its own window or terminal.
- On Windows, Snow now also recognises a campaign or co-op it finds already running, from the command line.

## Where
- `src/Snow.Core/Game/VeniceUnleashed.cs`, `src/Snow.Core/Platform/GameProcesses.cs`, `src/Snow.App/Launch/VuLauncher.cs`,
  `src/Snow.App/Launch/GameClosing.cs`
