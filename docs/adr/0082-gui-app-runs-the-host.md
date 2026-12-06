# The app runs Snow's host itself, or hands its work to a running `snow serve`

Status: Accepted

## Context
Snow's background services (the Battlelog launcher, LSX, presence, the download queue) are what `snow serve` runs.
The Avalonia app uses the same workflows as the CLI, through `Snow.App`, so both front ends behave the same.
A user may already have a `snow serve` running in a terminal, and two hosts for one user would fight over the same
ports and the same queue. A join that finds no host may try to start one at the same moment an account switch
restarts it. A host start that fails silently leaves joins failing without a reason, and nothing awaits the restart
that an account switch triggers.

## Decision
`AppHost` runs Snow's host for as long as the app is open. Before starting, it asks `HostControl.IsRunningAsync()`
whether another host runs; if so, the app marks itself `External`, has no queue or presence of its own, and sends its
starts and joins to that host through `HostControl.TryRunAsync`, like the CLI does. When no host answers, the join
says so ("Snow's host isn't running, so it can't join") instead of failing silently.

Starts and restarts are serialized with one `SemaphoreSlim(1, 1)`. A failed start is kept in `Problem` and reported
as a warning. When another account becomes active, the host stops and starts again for it (presence, friends and
LSX belong to an account); a host run by another Snow is left alone and follows the active account when it restarts.
`AppHost` passes a host's events on only while that host is the current one, so a stopped host's last download,
play or restart events don't reach the app. While no host runs, Downloads shows no running or queued rows.

Installs, updates, repairs, DLCs and language downloads all go through the host's download queue. Settings are saved
the moment they change, and the host is told to re-read the settings file. Quitting from the tray stops the host
(Battlelog's local server, presence) before the app ends.

## Consequences
- Only one host per user, whichever front end started it; the app's Downloads page is empty when it is external.
- Account switches cost a host restart.
- Host failures are visible in the status line and in later joins.

## Where
- `src/Snow.Gui/Services/AppHost.cs` (`AppHost`, `StartAsync`, `StartOnceAsync`, `RunInHostAsync`, account switch handling)
- `src/Snow.Gui/Snow.Gui.csproj`
- `src/Snow.Gui/ViewModels/DownloadsViewModel.cs` (`DownloadsViewModel`)
- `src/Snow.Gui/ViewModels/SettingsViewModel.cs` (`SettingsViewModel`)
- `src/Snow.Gui/App.axaml.cs` (`App.QuitAsync`)
