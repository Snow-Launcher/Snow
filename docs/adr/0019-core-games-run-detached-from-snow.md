# On Linux, games run in their own session with output to a per-game log

Status: Accepted

## Context
A game started as Snow's child is tied to Snow: closing the terminal Snow runs in ends it, and once Snow is gone the
game's next line of output (DXVK's, Wine's) kills it. Under Wine the game is not Snow's child anyway (`start.exe`
spawns it), so there is no wait handle. Game output is useful after a crash.

## Decision
- Start games through `setsid -f` and a small script (`detach.sh` in the log folder) that redirects output to
  `<LocalAppData>/Snow/logs/<game>.log` and closes stdin. The started process is `setsid`'s, which ends at once.
  The log is deleted when it passes 10 MB.
- Snow tracks a running game by its processes, not by the process it started; on Linux it waits for exit by polling
  `/proc/<pid>`.
- If the log folder or `detach.sh` cannot be written, the game is still started through `setsid -f`, with output to
  `/dev/null`, and the caller is told once that there is no log.
- Windows, or no `setsid`: start the game as it is.

## Where
- `src/Snow.Core/Platform/DetachedStart.cs` (`DetachedStart.Detach`)
- `src/Snow.Core/Platform/GameProcesses.cs` (`GameProcesses.WaitForExitAsync`)
