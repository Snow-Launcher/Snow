# A chosen older build is pinned in the game's build record

Status: Accepted

## Context
EA lists many older builds of a game next to the live one. Those read so far (Battlefield 4 1.2.0.2 and 1.5.2.34169, Battlefield 3
from 2015) are whole games, not patches. Some listed builds are gone from EA's servers and answer 404 (Battlefield 3 `bf3_patch8`).
Versions aren't unique (Hardline lists one file three times as 1.0.0.2) and old builds have none. Everything that touches an
installed game used the live build: updates, repairs, added languages, and the check for DLCs the game contains. On
an older build, each of them would mix in live files.

## Decision
- `snow download <game> --build <version or part of the build id>` accepts only a single match and reads the build's file list
  before anything on disk changes. Without a value it lists the builds.
- The chosen build is written as `pinned=` to `__Installer/snow-build.txt` once work on the folder begins.
  `InstalledBuild.Record` keeps that line. Updates, repairs, languages and the DLC check use the pinned build, else the live one.
  If EA stops listing the pinned build, Snow says so instead of going to the live one.
- An installed game goes through the update, not the install: it removes files the chosen build doesn't have, and
  cancelling the job never deletes the game.
- A pinned game's DLCs aren't updated either, and a repair uses the DLC build that is recorded.
- `--build live` removes the pin and updates to the live build.
- The command goes to a running Snow as `queue-build`. A Snow from before this ignores unknown fields and would install the
  live build for `queue`, but it refuses a command it doesn't know.

## Where
- `src/Snow.Content/Library/BuildChoice.cs`
- `src/Snow.Core/Game/InstalledBuild.cs` (`Pin`, `Pinned`)
- `src/Snow.App/Install/GameUpdates.cs`, `src/Snow.App/InstallService.cs`
- `src/Snow.Cli/Commands/GameFileCommands.cs` (`ChooseBuildAsync`)
