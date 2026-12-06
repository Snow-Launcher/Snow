# Ctrl+C, SIGHUP and SIGTERM cancel the command instead of ending the process

Status: Accepted

## Context
Long-running commands (`serve`, `launch`, `join`) change system state while they run: they host local servers and
apply an EA client stub in the registry. Under umu, restoring each registry value takes a few seconds. If the process
ends on the spot at Ctrl+C, a closed terminal (SIGHUP; on Windows the console window closing) or a kill/logoff
(SIGTERM), the stub stays applied and the EA app is broken.

## Decision
`CliSupport.StopOnSignals` registers SIGINT, SIGTERM and SIGHUP with `PosixSignalRegistration`, sets
`context.Cancel = true` and cancels the command's `CancellationTokenSource`, so the normal shutdown path runs: it
stops the servers and restores the EA client stub. `SignalRegistrations` disposes the registrations together.
`snow uninstall` also puts back a stub left applied by a `serve`/`join` that did not exit cleanly.

## Consequences
- Stopping takes as long as the cleanup; a second signal does not force an exit.
- A hard kill (SIGKILL) still leaves the stub; `uninstall` and the next run repair it.

## Where
- `src/Snow.Cli/Commands/CliSupport.cs` (`StopOnSignals`)
- `src/Snow.Cli/Console/SignalRegistrations.cs`
- `src/Snow.Cli/Commands/SnowSetupCommands.cs` (`Uninstall`)
