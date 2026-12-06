# EA Anti-Cheat games are started through the Windows shell, and the client stub points at a windowless program

Status: Accepted

## Context
Battlefield 2042 (and other EA Javelin Anti-Cheat titles) ship `EAAntiCheat.GameServiceLauncher.exe` next to the game
exe. The anti-cheat rejects a game that Snow starts directly (parent `snow.exe`/`snow-app.exe`) with a "Security
Violation": "EA Javelin Anticheat encountered an invalid system configuration" (error 22/15), and kills the game
(`bf2042.exe` exit `0x186AA`). The EA app starts the game through the Windows shell; the anti-cheat accepts that.
A method that passes the check: write a short temporary `.cmd` that sets the EA launch environment and
`start`s the anti-cheat launcher, then run it with `ShellExecute(open, SW_HIDE)` so the shell starts it like a normal
user launch (never elevated). Reparenting the game to `explorer.exe` directly was tried and did not pass the check; an
`EADesktop.exe` dummy parent is not needed and is suspected of contributing to FC account bans, so Snow does not use one.

The EA client path Snow stubs in the registry (so games use Snow's LSX instead of starting the real EA app) must point
at a real program with no window. An empty value crashes Titanfall 2, BF1 and 2042; `conhost.exe` can open console
windows for newer titles (BF6, BF Labs). `sdiagnhost.exe` is a real, windowless system program and is used instead.

## Decision
- `GameLauncher.UsesEaAntiCheat` is true when `EAAntiCheat.GameServiceLauncher.exe` sits next to the game exe, and for
  such a game Snow launches that launcher, not the game exe. On Windows (not Wine) it starts through
  `ShellGameLaunch.TryStart`: a temporary `.cmd` in the user temp folder sets Snow's launch environment with `set`, `cd`s
  to the game folder, `start`s the anti-cheat launcher, and deletes itself; the `.cmd` runs via `ShellExecute("open",
  SW_HIDE)`. The game is thus started by the shell, as the EA app does, never elevated.
- If `ShellExecute` fails, Snow warns and falls back to a direct launch.
- The EA client stub (`EaClientRedirect.NoOpExe`) points at `sdiagnhost.exe` instead of `conhost.exe`.
- Under Wine the direct launch is kept; Linux anti-cheat support is out of scope.

## Consequences
- The launched game is not a child of Snow. Snow already tracks a running game by scanning processes under the install
  directory (`IsAnyRunningUnder`), not by a process handle, so tracking, cloud saves and presence still work.
- The EA launch environment is written to a self-deleting `.cmd` in the user temp folder for the moment of launch. It
  holds the same tokens Snow sets for any launch.
- The anti-cheat service itself (machine-wide, `C:\Program Files\EA\AC\`) must be installed; Snow does not install it.

## Files
- `src/Snow.Core/Platform/ShellGameLaunch.cs`
- `src/Snow.Core/Battlelog/GameLauncher.cs`
- `src/Snow.LocalServer/EaClientRedirect.cs`
