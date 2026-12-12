# Under Wine, a relay inside the prefix reads the game's snowroller pipe and Battlelog gets the real states

Status: Accepted

## Context
BF3, BF4 and Hardline report their state over a named pipe (`venice_snowroller`, `warsaw_snowroller`,
`omaha_snowroller`). On Windows Snow reads it and passes the states to Battlelog on `:4219` (0020, 0047). Under Wine the
pipe exists only inside the prefix's wineserver, so Snow made the states up (0116). BF3 never opens an LSX connection
(it signs in from the command line), so 0116's signals didn't reach it and BF3 stayed on timers.

The game is the pipe server and pushes every state to each connected reader without being asked. Messages are
`"KE"`, a 16-bit length, a key length byte, the key, a 16-bit value length and the value, the same in the 32-bit BF3 and
the 64-bit BF4 and Hardline.

## Decision
- `tools/state-pipe-relay/relay.c` (built with MinGW like the Discord bridge, embedded in Snow.App, extracted to
  `Snow/bin/snow-state-pipe-relay.exe`) runs in the game's prefix with `<pipe name> <port> <key>`. It opens
  `\\.\pipe\<name>` (retrying for up to 15 minutes, but giving up as soon as nothing listens on Snow's port any
  more, checked every 5 s, so a crashed Snow leaves no relay behind), connects to Snow on loopback with the random key, copies the pipe's
  bytes to the socket and exits when the pipe closes.
- `StatePipeRelay` (Snow.App) starts it for each tracked game in that game's Wine setup (`Wine.ForGame`), accepts only
  the connection that sends the key, and hands `GameWatcher` the stream. When it gives a relay up (the game closed
  before the pipe opened, or Snow stops), it kills the process it started and also every process whose command line
  holds the key: under umu the Windows relay runs in its own container, not as a child of `umu-run`, and a leftover
  relay kept the prefix busy for up to 15 minutes, which blocked umu's `waitforexitandrun` calls (seen 2026-12-05). `GameWatcher` reads it with the same parser as
  the Windows pipe and keeps partial messages across reads.
- A real state from the pipe always wins over a made-up one; 0116's signals and timers only cover the first second
  before the relay connects, and games or setups where it can't.
- With `--verbose`, `[pipe] bytes …` lines show the raw messages.
- The app's join card follows the same states: `GameStatusFeed` (Snow.App) watches the pipe of every running game,
  "Loading the map" starts at GameLoading or WaitForLevel and "In game" at Game. An `ERR_…` Alert ends the card with a
  short reason (`GameStatus.Describe`, for example "Wrong server password."). A kick or ban alert is the code, three
  numbers and the server's reason, percent-encoded (seen from BF3 on 12 Dec 2026, and how Battlelog's `Alert` handler reads
  it); Snow appends that reason. After `State_Game` the card is gone, so a kick then shows a notification (`RemovalWatch`,
  kind "kicks"); a new `State_Connecting` starts over, a map change doesn't.
  A join started by Battlelog has no card, so there a kick shows the notification while connecting or loading too
  (`PlayState.IsFromBattlelog`). Other `ERR_DISCONNECT…` and `ERR_SERVERCONNECT…` codes show it as well ("Disconnected
  from …"), as Battlelog's bar does: BF3 sends `ERR_DISCONNECT_GAME_GENERICERROR` when the server drops the player.
  Text after the three numbers is appended as the reason there too; Battlelog ignores it for that code.
  Switching servers also ends the old game, so these wait 15 s and are dropped when Snow started the game again since that
  connection began. `DISCONNECTEDBYCLIENT` after playing is the player leaving and shows nothing. Without states the card falls back to
  Battlelog's "on a server" and its timer.

## Consequences
- Verified live on 2026-12-04 with BF3, BF4 and Hardline: Init, NotLoggedIn, Ready, Connecting, GameLoading,
  GameWaiting, Game and the closing Alert arrive as on Windows; after a crash the pipe closes and Battlelog shows
  "Closed down" at once.
- "You have already joined this server" right after a crash comes from EA's backend (the old slot isn't dropped yet),
  not from Snow.
- Builds without MinGW (Windows) don't embed the relay; there the pipe is read directly anyway.

## Where
- `tools/state-pipe-relay/relay.c`, `src/Snow.App/Snow.App.csproj`
- `src/Snow.App/StatePipeRelay.cs`, `src/Snow.Core/Game/IStatePipeRelay.cs`, `src/Snow.Core/Game/GameWatcher.cs`
- `src/Snow.LocalServer/Battlelog/BattlelogGameState.cs`, `src/Snow.App/SnowHost.cs`, `src/Snow.App/Host/BattlelogLauncher.cs`
- `src/Snow.Core/Game/RemovalWatch.cs`, `src/Snow.Core/Game/GameStatus.cs`, `src/Snow.App/Host/GameStatusFeed.cs`, `src/Snow.Gui/ViewModels/JoinStatusViewModel.cs`
- `tests/Snow.Core.Tests/GameWatcherStreamTests.cs`, `tests/Snow.Core.Tests/GameStatusTests.cs`
