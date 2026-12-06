# Game registry keys are read in both views, from Wine's registry file when fast and from Wine itself when fresh

Status: Accepted

## Context
EA's installers write a game's keys under either the 64-bit view or `WOW6432Node`; the BF games are 32-bit and write
under `WOW6432Node`. On Windows the `Registry32` view resolves an un-prefixed key there, while `Registry64` handles
keys that already name `WOW6432Node`. Under Wine the HKLM hive is the prefix's `system.reg`, which can be read without
starting Wine. Wine flushes that file a while after a change: up to a minute while a program keeps the prefix running.
Wine's `reg export` writes UTF-16 with a BOM. In `system.reg`, string values are `"Name"="Value"` (or
`"Name"=str(2):"Value"` / `str(7):`), escaped C-style (`\\`, `\"`, control characters, `\xNNNN` for non-ASCII).
`reg delete` of a value that is already absent exits non-zero, so its exit code cannot tell "absent" from "failed".
An uninstaller may remove a key moments before Wine writes the file.

## Decision
- Behind `IMachineRegistry`: Windows reads both views; Wine reads `system.reg` directly for lookups whose values were
  set long ago (install locations), and asks Wine live (`reg query` / `reg export`, `/reg:64`) for subkeys, trees and
  values right after a change.
- Wine writes go through `reg add ... /reg:64` (so a `WOW6432Node` path is literal); key deletion treats an already
  missing key as success.
- The literal key's value wins over its `WOW6432Node` twin.

## Consequences
- Fast reads may be stale right after a change; callers that need freshness use the live calls, which start a Wine
  process each.

## Where
- `src/Snow.Core/Platform/MachineRegistry.cs` (`IMachineRegistry`, `WineMachineRegistry`, `WindowsMachineRegistry`)
- `src/Snow.Core/Platform/WineRegistry.cs` (`WineRegistry`)
- `src/Snow.Core/Platform/Wine.cs` (`RegAdd`, `RegQuery`, `RegDeleteIfPresent`, `RegKeyExists`)
