# How the CLI starts games: BF3's Battlelog modes, suspended starts, Steam copies, VU and joins

Status: Accepted

## Context
Games differ in how they can be started outside the EA app:
- Battlefield 3 has no menu of its own; Battlelog offers its campaign and public co-op (missions `COOP_00x`). Started
  bare, BF3 only shows that it starts.
- A Steam copy's executable is DRM-wrapped and needs Steam's app context (Steam must be running).
- Instrumentation tools need to attach before any game code runs, and a game started without the EA environment hands
  off to the EA app.
- Venice Unleashed runs without LSX once its account is linked; to link, VU reads the EA token over LSX.
- Only BF3, BF4 and Hardline have a Battlelog server-join flow (the `/{section}/launcher` reservation endpoints).
  BFV, The Sims 4 and other titles launch; they do not "join a server". A server GUID alone does not say which
  Battlelog it belongs to.
- The EA client stub needs admin rights for BFH and BFV.

## Decision
- `launch bf3` starts the campaign, or with `--coop [mission]` a public co-op match; `--raw` starts the bare game.
  A mission can be given by id, by its last digits or by part of its name.
- Commands that take `[game] [dir]` look up which game is in the folder when only a folder is given: first among the
  games Snow knows by name, without asking EA, then in the whole library, by the folder's own manifest. They end with an
  error if none fits. Only with neither given do they mean Battlefield 3.
- `--steam-appid <id>` launches with Steam's app context.
- `--suspended` creates the process paused with the EA environment (so it does not hand off to the EA app), prints its
  PID and waits. Otherwise it is the normal direct start: license, EA launch token and Snow's LSX, hosted while the game
  runs. Without LSX the game waited on a black screen after resuming.
- `launch vu` installs VU when needed and passes extra arguments (such as a `vu://join/<guid>` link) unchanged;
  `--lsx` hosts Snow's LSX in place of the EA app for account linking.
- `join` requires the game (`join <bf3|bf4|bfh> <serverGuid>`); `--pw` and `--role` values are not positionals.
- A `snow://<game>/launch` link launches EA-app-free with `--stub-ea`; a `snow://.../join/<guid>` link joins.
- `friends join <name>` finds the friend's server from their Snow status, Battlelog or bflist and joins it, in their
  squad on a Battlelog game unless `--server-only`, and with Snow's own VU launch for Venice Unleashed.
- `launch` itself proves an install and its OOA license by actually starting the game.

## Consequences
- See the issue about `--stub-ea` silently failing without admin rights.

## Where
- `src/Snow.Cli/Commands/LaunchCommands.cs` (`LaunchGameAsync`, `CoopMissionId`, `LaunchVuAsync`, `HandleSnowLinkAsync`,
  `JoinCommandAsync`, `JoinPositionals`)
- `src/Snow.Cli/Commands/CliSupport.cs` (`HasBattlelogJoin`)
- `src/Snow.Cli/Commands/FriendsCommands.cs` (`JoinFriendAsync`)
