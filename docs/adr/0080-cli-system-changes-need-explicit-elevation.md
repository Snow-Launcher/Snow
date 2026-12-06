# Snow never installs system packages, and runs its own admin steps through sudo or a UAC prompt

Status: Accepted

## Context
Running games on Linux needs system packages (Wine dependencies, 32- and 64-bit libraries), which only root can
install, in distro-specific ways (Debian multiarch, Fedora `lib64`, Arch `lib32`). A few Snow features need a one-time
system change: the Gravatar relay for BF4's Battlelog pages needs a hosts entry and, on Linux, binding port 80 without
root. PunkBuster's tools and game touchups write Program Files/HKLM on Windows.

## Decision
- `doctor` checks what Snow needs from the system (looking for shared libraries in the distro's 32/64-bit lib dirs)
  and says how to fix what is missing; Snow never installs system packages itself. Everything else (prefix, DXVK,
  touchup, OOA license, PunkBuster) it sets up on its own; `setup` is re-runnable and also repairs a half-set-up
  install, and a failed step stops the rest.
- `CliSupport.RunElevated` re-runs Snow itself for one command with admin rights: `sudo` in the same terminal on Linux,
  the `runas` elevation prompt on Windows; a declined prompt returns 1.
- `gravatar on`/`off` call the elevated `system-on`/`system-off` subcommands for the system part, then change the
  setting.
- The `wine` setup (runner and prefix) is saved to `wine.json` so it also applies when the desktop opens a `snow://`
  link; `SNOW_RUNNER`, `SNOW_WINEPREFIX`, `SNOW_PROTON` and `SNOW_WINE` override it.

## Consequences
- Users see exactly which root actions happen, and when.
- On Linux an elevated step needs a terminal for the sudo password.

## Where
- `src/Snow.Cli/Commands/WineCommands.cs` (`DoctorAsync`, `SetupCommandAsync`, `SetupGameAsync`, `WineCommandAsync`)
- `src/Snow.Cli/Commands/CliSupport.cs` (`RunElevated`)
- `src/Snow.Cli/Commands/SettingsCommands.cs` (`GravatarCommand`)
