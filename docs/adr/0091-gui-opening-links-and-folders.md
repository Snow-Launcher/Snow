# Battlelog links open in Snow's Battlelog browser; folders open as one argument without a trailing separator

Status: Accepted

## Context
Battlelog turns Linux browsers away and hides its join buttons. Snow has its own Battlelog browser (on Linux, a
Firefox profile that reports Windows) that can be signed in with Snow's EA access token. Explorer does not parse
arguments by the C runtime's rules: a quoted path with a trailing separator such as `"D:\Games\Battlefield 3\"`
reads as ending in `\"`, Explorer cannot find it and opens Documents instead. Paths often contain spaces.

## Decision
- `Links.Open` accepts only `http`/`https`. Links to `battlelog.battlefield.com` go to `BattlelogBrowser`, signed in
  with `Links.Token` (Snow's access token, set at start) when it has been a while; everything else goes to the
  default browser.
- `AppUi.OpenFolder` passes the folder as a single argument without a trailing separator.
- "Command line" in the settings and the tray menu opens a terminal with Snow's command line first on its `PATH`, so
  `snow` works even when the PATH change of the installation hasn't reached the desktop yet. Windows gets `cmd.exe`, which opens
  in the user's default terminal. Linux has no common way to ask for one, so Snow takes the first it finds of a fixed
  list, starting with `xdg-terminal-exec` and `x-terminal-emulator`, which follow the user's choice.

## Where
- `src/Snow.App/CommandLineWindow.cs` (`CommandLineWindow.Open`)
- `src/Snow.Gui/Services/Links.cs` (`Links.Open`)
- `src/Snow.Gui/Services/AppUi.cs` (`OpenFolder`)
- `src/Snow.Gui/App.axaml.cs` (`Links.Token`)
