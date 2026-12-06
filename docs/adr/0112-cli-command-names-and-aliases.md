# CLI command names follow one scheme; old names stay as hidden aliases; help comes from the command table

Status: Accepted

## Context
`snow` grew one command at a time. Names mixed singular and plural (`account` next to `friends`, `servers`,
`downloads`), verb-noun and noun-verb (`join-register`, `bl-get`, `debug-personas`), and developer tools (`sal`,
`catalog`, `entitlements`, `download-info`) sat between user commands without being documented. `uninstall` meant
both "remove a game" and "remove Snow". `profile` was in two entries, so `snow profile bf3 add ...`, as the help
showed it, ran the player lookup. Flags meaning the same thing had different names (`--pw` and `--password`;
`--spectate` and `--role spectator`; `--locale` and `--language`), and `friends join` took the value after `--pw` as
part of the friend's name. The help was one hand-written block, separate from the table, and `--help` after a command
was not read at all: `snow uninstall --help` uninstalled Snow, `snow download --help` downloaded BF3.

## Decision
Names:
- Commands that act on a game are verbs: `download`, `update`, `repair`, `move`, `remove`, `launch`, `join`,
  `setup`, `activate`, `locate`, `touchup`, `watch`.
- Commands that manage a list of things are that thing in the plural, with an action word after it (noun, then
  verb): `accounts`, `friends`, `servers`, `downloads`, `reports`, `profiles`, `languages`, `games`, `settings`,
  `notifications`. `dlc`, `cloud`, `wine`, `cache` are mass nouns and stay singular. Per-game settings put the game
  before the action: `profiles <game> add`, `languages <game> prune`, `cloud <game> pull`, `wine <game> set`.
- Long names are the canonical ones (`punkbuster`, not `pb`). Words inside a name are joined by a dash
  (`self-update`, `stub-ea`).
- Tools for looking at EA's and Battlelog's raw data live under `snow debug <tool>`. They are left out of `snow --help`, which ends with "Developer tools: snow debug"
  instead; `snow debug` lists them. Users don't need raw EA data, and the main help stays shorter. `links register` registers
  `snow://`. A table entry may have a name of several words; it gets the arguments from its last word on, so the
  command code reads the same arguments as before.
- `remove <game>` removes a game; `uninstall` removes Snow.
- A command that changes something shows its state when given no action: `stub-ea` alone now reports instead of
  disabling the EA app.

Flags: `--password` (also `--pw`) everywhere a server password goes; `--spectate` wherever one can join (on `join`,
the same as `--role spectator`); `--language` for a game locale (also `--locale` on `touchup` and `debug catalog`);
`--json` for machine-readable output; `--yes` to do what was only shown; `--force` to overwrite; `--check` to only
look; `--verbose` for more detail. Exit codes: 0 done, 1 failed, 2 wrong usage or unknown command.

Aliases: every name and flag that worked before keeps working, as a hidden alias (not in the help):

| Old | Now |
| --- | --- |
| `account` | `accounts` |
| `friend`, `report`, `notify`, `queue`, `updates`, `verify`, `language` | `friends`, `reports`, `notifications`, `downloads`, `update`, `repair`, `languages` |
| `profile <game> ...` (game alias, or a profile action third) | `profiles <game> ...` |
| `profile <name>` (anything else) | `player <name>` |
| `uninstall <game>` | `remove <game>` |
| `pb` | `punkbuster` |
| `join-register` | `links register` |
| `debug-personas`, `bl-get`, `sal`, `entitlements`, `catalog`, `download-info`, `download-list` | `debug personas`, `debug battlelog`, `debug sal`, `debug entitlements`, `debug catalog`, `debug download-info`, `debug download-list` |
| `--pw`, `--locale`, `--languages` | `--password`, `--language`, `--language` |

An alias that collides with another command is a hidden table entry with `AliasOf` and a `When` condition, placed
before the command that otherwise owns the name; a plain alias is in the command's `Aliases`. Names match without
regard to case. Of two matching entries the one with more words wins, then the earlier one. The internal word
`gravatar system-on|system-off` (run elevated by `gravatar on|off`) is left out of the help on purpose.

Help: each entry carries its section, its usage lines and its options. `snow --help` is built from the table, section
by section (the Linux section only off Windows). `snow <command> --help`, `-h` or `snow help <command>` prints every
listed entry sharing that first word, with their options, and runs nothing. For `wine` and `launch vu`, whose later
arguments go to another program, only a help flag right after the command name counts. A first word that only names
a group (`snow debug`, `snow links`) prints that group's help with exit code 2.

## Consequences
- Scripts, the GUI and the app's elevated steps (`serve`, `stub-ea on|off`, `gravatar system-on|off`) work unchanged.
- `snow profile <word>` now depends on its arguments; a player called like a game alias (`bf3`) needs `snow player`.
- A new command needs its help lines in the table; tests check that every listed command has them and that each old
  name still reaches its command.

## Where
- `src/Snow.Cli/CommandTable.cs` (`All`, `Sections`, `Find`, `CliMatch`)
- `src/Snow.Cli/CliCommand.cs` (`CliCommand`, `HelpLine`)
- `src/Snow.Cli/HelpText.cs`
- `tests/Snow.Core.Tests/CliCommandTableTests.cs`
