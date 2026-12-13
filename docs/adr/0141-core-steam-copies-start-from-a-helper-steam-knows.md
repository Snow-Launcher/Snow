# Steam copies start from a helper process that Steam knows as the game

Status: Accepted

## Context
BF3 and Hardline start from Battlelog or Snow, never from Steam's Play button (ADR 0102 sends that to Battlelog), so
Steam didn't show a Steam copy as running and its overlay was missing. A player watched the EA app with Process
Explorer (2026-12-13): `EADesktop.exe` starts `EASteamLauncher.exe`, which starts `BF3WebHelper.exe`, which starts
`bf3.exe`. Only the launcher and `EASteamAuthHelper.exe` have `steam_api64.dll` and `steamclient64.dll` loaded; the web
helper and `bf3.exe` only have `GameOverlayRenderer.dll`. The launcher stays until the game exits.

BF3 doesn't talk to Steam itself, so passing it `SteamAppId` isn't enough. `GameOverlayRenderer64.dll` hooks
`CreateProcess` in the process that loads it and loads the overlay into each program that process starts. Checked
here: a .NET process that loads it passes it on to a 64-bit and to a 32-bit child.

## Decision
- On Windows, when the copy has a `steam_appid.txt` and "Launch via Steam" is on for the game, the three Battlelog
  starts (the Battlelog page, Snow's join, campaign and co-op) run Snow's own program with `--start-in-steam`. So does
  a start that came from Steam's Play button, whatever the setting says.
- The helper connects to Steam as the game's app, loads `GameOverlayRenderer64.dll` from the user's Steam folder,
  starts the game, and stays until it and the programs it handed over to (BF4's `BFLauncher.exe`) have exited. Nothing
  of Valve's is shipped.
- It is a separate process, not the app: Steam tracks the process that connects, and Steam's Stop ends it.
- `BF3WebHelper.exe` isn't used. It starts the game and tells Battlelog its state, which Snow does itself.
- The join command works only once, so the game is started by one process only. If Steam isn't running, the helper still
  starts the game, with only the Steam variables Snow gave it. Snow starts the game itself only when the helper reports that it couldn't,
  or ended before it tried; if the helper ends while starting it, the join fails instead of starting twice.
- The helper gets the game's path and raw command line in an environment variable, which it removes before starting the
  game, since they hold sign-in codes and quoting them again could change them. What it did goes to Snow's log.
- If the setting is on and Steam is closed, Snow starts it first (`steam.exe -silent`) and waits until its registry key
  `ActiveProcess` names a signed-in user, for 30 seconds at most; then the game starts without Steam and Snow says so. A player expected
  this, since Play already opens Steam (2026-12-13). Snow's joins wait before reserving the spot, so it isn't lost meanwhile. On the
  Battlelog page the spot is already reserved, and a second request from the page during the wait starts nothing. A Steam that
  has run for a minute with nobody signed in isn't waited for.
- Games with EA's anti-cheat don't use it: there the link handler connects to Steam itself (ADR 0102). For all other
  games it no longer does, so a game isn't registered twice.

## Consequences
- Steam's Stop closes the game too, not only the helper (reported by the same player, 2026-12-13).
- A player confirmed status and overlay for a Steam copy of BF3 (2026-12-13), started from Battlelog and from Snow,
  and for BF4 started with Steam's Play button. Hardline isn't confirmed yet.

## Where
- `src/Snow.Core/Platform/SteamStart.cs`, `src/Snow.App/LaunchTools.cs` (`StartSteamAsync`)
- `src/Snow.Core/Platform/SteamGameHost.cs`, `src/Snow.Core/Platform/SteamPresence.cs` (`LoadOverlay`)
- `src/Snow.Core/Battlelog/GameLauncher.cs` (`ShowInSteamAs`), `src/Snow.App/LaunchTools.cs`
- `src/Snow.App/Host/BattlelogLauncher.cs`, `src/Snow.App/Launch/BattlelogJoiner.cs`,
  `src/Snow.App/Launch/DirectLauncher.cs`, `src/Snow.Cli/Commands/LaunchCommands.cs` (`ShowInSteam`)
