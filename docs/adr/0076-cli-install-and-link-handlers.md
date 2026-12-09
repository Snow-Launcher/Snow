# Snow installs itself as one per-user executable and keeps the snow:// handler pointed at the installed copy

Status: Accepted

## Context
Snow ships as a single self-contained executable (Release: `SelfContained`, `PublishSingleFile`, no PDB; Debug stays a
normal build for fast iteration, built for the host OS unless `-r` says otherwise). Users download it and double-click
it, run it from a terminal, or get it from a `.deb`. The `snow://` scheme (links from Discord: join a server, launch a
game) and the `qrc://` scheme (EA's sign-in callback) must point at an executable that keeps existing. Facts:
- Under `dotnet run` the process path is `dotnet`, not the app, so registering it breaks links.
- A dev build has `Snow.dll` next to the executable; a `.deb` installs under `/usr/`.
- A single-file build loads code from its own file on demand, so nothing may run after that file is deleted, and
  Windows cannot delete a running executable.
- A double-clicked console window on Windows closes the moment the process returns. A Linux file manager gives no
  terminal to talk in.
- Snap Firefox keeps Snow's Battlelog browser profile under `~/snap/firefox/common/snow-battlelog`.
- Wine prefixes and games can hold hours of downloads.

## Decision
- `install` copies the published executable to a per-user folder on PATH (`SelfUpdate.InstalledPath`: Linux
  `~/.local/bin`, which the default `~/.profile` adds; Windows `%LOCALAPPDATA%\Programs\Snow`, added to the user PATH),
  adds an app menu entry and points `snow://` at it. It refuses to install from `dotnet run` or a dev build.
- Every normal run re-registers `snow://` (except the `uninstall` run): to the installed copy once one exists, so a dev
  or publish-folder run never takes links over; never to `dotnet`.
- A run with no arguments from a copy that is not the installed one, not a dev build and not under `/usr/` is treated
  as a downloaded file being double-clicked: it installs itself and offers to sign in. Without a terminal it shows a
  notification and starts Snow from its menu entry; on Windows it waits for Enter before closing the window.
- When the OS starts Snow as the `qrc://` handler, it forwards the callback to the loopback listener the running
  `login` command waits on, then exits. A `snow://` link is handled and the process exits.
- `uninstall` removes the link handlers and the menu entry, puts back a leftover EA client stub, keeps accounts,
  settings and saved licenses unless `--purge` (which also deletes the Snap Firefox profile), and never touches Wine
  prefixes or games; it names the current prefix, read before `--purge` deletes `wine.json`, which says where it is. Deleting its own executable is the
  last step; on Windows a detached `cmd` deletes it after the process has exited.
- Putting back the EA client stub writes machine-wide values, so a non-elevated `uninstall` on Windows asks for
  administrator rights for that step (`stub-ea off`) before anything is deleted.
- A step of `uninstall` that fails (the EA client stub stays, a `--purge` folder or a file can't be deleted, the PATH
  can't be written) is reported, the remaining steps still run, and `uninstall` exits with 1. Stopping halfway would
  leave the link handlers gone but the program in place.
- The user PATH is changed in `HKCU\Environment\Path` directly, read without expanding `%VAR%` entries and written
  back with its value kind (`REG_EXPAND_SZ` when it doesn't exist yet). Going through .NET's user environment
  variables would expand entries such as `%USERPROFILE%\bin` and store the value as `REG_SZ`, so they no longer follow
  the variable. Snow's folder is matched against the expanded form of each entry, the other entries are written back
  unchanged, and nothing is written when nothing changes. After a change Snow broadcasts `WM_SETTINGCHANGE`
  (`Environment`), so Explorer and new terminals see it without signing out.

## Consequences
- Links survive rebuilds and keep working from Discord.
- See the issues about the silent scheme-registration failure and the fixed 2-second wait before deleting on Windows.

## Where
- `src/Snow.Cli/Snow.Cli.csproj`
- `src/Snow.Cli/Program.cs`
- `src/Snow.Cli/Commands/SnowSetupCommands.cs` (`Install`, `TryAutoRegisterScheme`, `IsDownloadedCopy`, `FirstRunAsync`,
  `Uninstall`, `InstalledExePath`, `HandlerExe`)
- `src/Snow.App/UserPath.cs`
