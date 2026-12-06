# Tests never touch the real machine: fake registry, fake Wine, temp folders

Status: Accepted

## Context
Snow moves and deletes game folders, edits the Windows or Wine registry, runs Wine and writes the user's
settings. Tests that ran those for real would damage the developer's installs and depend on the machine.

## Decision
Tests that exercise such code run against in-memory doubles and a temporary folder:
- `FakeRegistry` keeps keys and string values in memory and records every change.
- `FakeWine` has no prefix and runs nothing; it only counts a game's scope, and maps paths like Wine's
  default Z: drive when Wine is needed. On Windows, where a path is already a Windows path, it leaves paths as they
  are ([ADR 0128](0128-tests-run-on-windows-and-linux.md)).
- `TempSettings` gives each test its own settings file in the temp folder, never the user's.
- Moving and uninstalling a game (`GameFilesTests`) works only inside a temp folder.

## Consequences
- The suite is safe to run on a machine with real games installed.
- The doubles must follow the real interfaces' behaviour, or tests pass against something that differs.

## Where
- `tests/Snow.Core.Tests/HostPartsTests.cs` (`FakeWine`, `FakeRegistry`, `TempSettings`)
- `tests/Snow.Core.Tests/GameFilesTests.cs`
