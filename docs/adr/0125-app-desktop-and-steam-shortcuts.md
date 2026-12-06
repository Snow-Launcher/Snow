# A game page can add a desktop shortcut, an app menu entry or a Steam shortcut that starts the game through Snow

Status: Accepted

## Context
People start games from their desktop or app menu, and on a Steam Deck from Steam's Game Mode, which only shows Steam
games and non-Steam shortcuts. `snow://launch/<game>` links only know the Battlefield aliases, so they can't start
every game. Steam tracks a non-Steam game while the process it started runs, and its Stop button ends that process;
`snow launch` returned right after handing the start to the app.

## Decision
- `snow launch <game> --follow` hides its own console window on Windows, starts Snow's app in the tray if it isn't running, hands it the start and waits until the game ends, using the host's `follow` command the Steam-link
  path already had. Stopping the command (Steam's Stop) asks the game's windows to close.
- Both shortcuts run `snow launch <game> --follow` with the CLI Snow installed (`~/.local/bin/snow`,
  `%LocalAppData%\Programs\Snow\snow.exe`), under the library's cleaned-up name (`GameNames.Clean`).
- Desktop shortcut and app menu entry are separate, each added and removed on its own (`ShortcutPlace`). On Linux
  both are `snow-game-<id>.desktop`, one in the XDG desktop folder (`user-dirs.dirs`, so `~/Schreibtisch` on a German
  system, executable and marked trusted with `gio`), one in `~/.local/share/applications`, with the game's square key
  art as icon. On Windows a `.lnk` that starts minimised, on the desktop or in the Start menu's Programs folder, with the
  game's own exe as its icon (Snow's icon when the game isn't installed). The `.lnk` file name is the cleaned-up name
  made valid for Windows (`GameShortcuts.FileName`): `:` becomes ` -` ("Battlefield - Bad Company 2"; a `:` would
  write an NTFS alternate data stream instead of the shortcut), `<>"/\|?*` and control characters go, and trailing
  dots and spaces are trimmed. The fixed Windows set is used rather than `Path.GetInvalidFileNameChars`, which on
  Linux only knows `/`. Checking and removing use the same name.
- `snow launch bf3` and `snow launch bfh` open Battlelog signed in, like the app's main button, and start Snow's app in
  the tray first so Battlelog's Join reaches it; so do the shortcuts and the Steam entry. `--campaign` and `--coop`
  start those directly. Battlelog runs in the browser, so with `--follow` the command returns once Battlelog is open
  and Steam doesn't show the game as running.
- Steam shortcut: an entry in every Steam user's `userdata/<id>/config/shortcuts.vdf`, a binary key/value file
  (`BinaryVdf` reads and writes it; an unknown value type stops Snow instead of guessing, and the old file is kept as
  `shortcuts.vdf.snow-backup`). The entry's app id is CRC32 of the quoted exe and the name with the top bit set, as
  Steam computes it; adding again replaces the entry, removing renumbers the rest. Cover and key art go into
  `config/grid` as `<appid>p.jpg`, `<appid>.jpg` and `<appid>_hero.jpg`. A dev build's .NET location goes into the
  launch options as `DOTNET_ROOT=… %command%`.
- Steam rewrites `shortcuts.vdf` when it quits, so Snow only changes it with Steam closed; the app offers to close
  Steam (`steam -shutdown`) first. The Steam button shows only when Steam has a `userdata` folder.

## Consequences
- The Steam shortcut is untested against a real Steam so far (no Steam on the development PC); the file format is
  covered by tests with a Steam-style file.
- On Windows the CLI is a console program, so Windows gives it a console window when a shortcut starts it. With
  `--follow` it hides that window at once when it owns it (`ConsoleWindow.HideIfOwn`, as for Steam's `link2ea://`
  starts), so only a brief flash remains; run from a terminal, the terminal stays visible.
- A shortcut made with an older installed CLI that lacks `--follow` won't start the game until Snow updates itself.

## Where
- `src/Snow.App/GameShortcuts.cs`, `src/Snow.App/GameNames.cs`, `src/Snow.Core/Platform/BinaryVdf.cs`, `src/Snow.Core/Platform/SteamShortcuts.cs`
- `src/Snow.Cli/Commands/LaunchCommands.cs` (`--follow`), `src/Snow.Gui/ViewModels/GameViewModel.cs` (`ToggleDesktopShortcutAsync`, `ToggleSteamShortcutAsync`)
