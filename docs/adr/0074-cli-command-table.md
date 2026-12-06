# CLI commands are entries in one ordered table, matched by name and an optional argument condition

Status: Accepted

## Context
`snow` has many verbs, and some share a name but mean different things depending on their arguments: `launch vu`
versus `launch <game>`, and `uninstall <game>` (remove a game) versus `uninstall` alone (remove Snow itself).

## Decision
Each verb is a `CliCommand` in `CommandTable.All`: the names it answers to, an optional `When` condition on the
arguments, and what it runs with a `CliContext` (the service provider and the arguments). Entries are matched in table
order, so a command with a `When` condition comes before the plain command of the same name. `CommandTable.Find`
returns the first match. Command classes are registered in the DI container by `CliServices`, each built with the
services it uses. Adding a command means adding an entry; the dispatch in `Program.cs` does not change.

## Consequences
- The order of entries matters; a conditional entry placed after its plain twin is never reached.
- `uninstall` with a non-option argument removes a game; without one it uninstalls Snow.

## Where
- `src/Snow.Cli/CommandTable.cs` (`All`, `Find`)
- `src/Snow.Cli/CliCommand.cs` (`CliCommand`, `CliContext`)
- `src/Snow.Cli/CliServices.cs`

## Amendment: names of several words, help in the table (ADR 0112)
Entries may have names of several words (`launch vu`, `debug sal`); of two matching entries the one with more words
wins, so those no longer need a `When` condition or a place before their plain twin. Each entry also carries its help.
`uninstall <game>` is now a hidden alias of `remove`.
