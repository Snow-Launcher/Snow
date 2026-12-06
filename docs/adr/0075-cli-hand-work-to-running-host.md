# The CLI hands long-running work to a running Snow host when there is one

Status: Accepted

## Context
A Snow host (`snow serve`, or the desktop app) may already be running. It owns the download queue, LSX, presence and
the Battlelog launcher. A download started from a terminal should survive Ctrl+C and a restart, and the app should see
it. A game started from the terminal should get the host's LSX and show in the user's status. Two hosts would fight
over the same ports and queue.

## Decision
- `download`, `update`, `repair` and DLC downloads of a known game go to the running host's queue
  (`CliSupport.QueueInHostAsync`), and the CLI only shows progress; Ctrl+C there stops watching, not the download.
  Test runs (`--max`, `--only`) and raw offer ids stay in the CLI process.
- `launch` goes through the host unless `--steam-appid` or `--stub-ea` is given; `friends join` is handed to the host
  when there is one.
- `settings` notifies the host (`settings-changed`) so a change such as the download cap applies at once.
- `serve` with a newer version installed hands over to it in the same terminal, after the old host has let go of its
  ports and the EA client stub.
- `self-update` asks whether a host is running before the file is replaced, because a single-file Snow loads parts of
  itself (the pipe code) from its own file on first use, and after the swap that file is the new version. A running
  host is then told to restart into the new version (it does so itself unless a game is running).

## Consequences
- Work started in a terminal continues in the background and shows in the app.
- Without a host, the CLI does the work itself, and it stops with the terminal.

## Where
- `src/Snow.Cli/Commands/CliSupport.cs` (`QueueInHostAsync`)
- `src/Snow.Cli/Commands/GameFileCommands.cs` (`DownloadAsync`)
- `src/Snow.Cli/Commands/LaunchCommands.cs` (`LaunchGameAsync`)
- `src/Snow.Cli/Commands/FriendsCommands.cs` (`JoinFriendAsync`)
- `src/Snow.Cli/Commands/SettingsCommands.cs` (`SettingsCommand`)
- `src/Snow.Cli/Commands/HostCommands.cs` (`ServeAsync`)
- `src/Snow.Cli/Commands/SnowSetupCommands.cs` (`SelfUpdateAsync`)
