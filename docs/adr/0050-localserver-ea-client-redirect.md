# The registered Origin client path is pointed at conhost.exe while Snow serves games

Status: Accepted

## Context
A game's Origin SDK has a "launch the EA client" step. Battlefield Hardline hard-gates startup on it:
when the registered client exists, BFH launches the real EA app, which seizes the LSX port and leaves
Battlelog stuck on "Initializing". BFH is 32-bit and reads `SOFTWARE\Origin`, which is redirected to
`HKLM\SOFTWARE\WOW6432Node\Origin`. `EA Core` (OriginLegacyCLI) is the legacy bridge BFH talks through to
reach LSX; stubbing it makes BFH hang while loading.

Writing HKLM on Windows needs administrator rights. Under Wine the values live in the prefix's registry
and need no elevation; Wine also ships `C:\windows\system32\conhost.exe`, and the path must be the one the
game sees inside the prefix.

A run can crash or be killed before it restores the registry, and a restore can fail.

## Decision
- `EaClientRedirect.Apply` sets `HKLM\SOFTWARE\WOW6432Node\Origin\ClientPath` to `conhost.exe` (a harmless
  no-op) and `HKLM\SOFTWARE\Electronic Arts\EA Desktop\InstallSuccessful` to `true`. `EA Core` is left
  alone. The game then falls through to Snow's LSX server (`EALsxPort`).
- The originals are read and saved to a JSON file **before** any value is stubbed; if the file cannot be
  written, `Apply` returns false with the reason and leaves the registry untouched. The originals are saved keyed `"subkey|value"` with `null` meaning
  the value was absent. Under Wine the file is `<prefix>/.snow-ea-client-backup.json`, so a leftover from
  one prefix is never restored into another; on Windows it is `%LocalAppData%/Snow/ea-client-backup.json`.
- A later run reuses an existing backup instead of re-reading the registry, because the registry is
  already stubbed and only the file holds the real originals. An original is captured only the first time.
- Finding Snow's own stub as the "original" means an earlier restore did not happen and the true original
  is unknown; it is treated as absent instead of restoring the stub forever (`Original`).
- Before backups moved into the prefix, Linux shared one file across prefixes. It cannot be matched to a
  prefix, so it is deleted on apply.
- `Dispose` keeps the backup file unless every value went back, so a failed restore is retried by the next
  run's `Dispose` (or `snow uninstall`) instead of the next `Apply` recording the stub as the original.
- Under Wine, deleting a value that is already gone also "fails", so only a `reg` tool that did not run
  counts as a failed restore. On Windows each key is restored on its own, so one failure does not stop
  the others.
- Without elevation on Windows, `Apply` reports that and does nothing.
- **Security:** the backup file lives in a folder the user (and anything running as the user) can write, but
  `snow stub-ea off` and `snow uninstall` restore it into HKLM elevated. So `LoadBackup` keeps only the
  entries `Apply` itself saves, `SOFTWARE\WOW6432Node\Origin|ClientPath` and
  `SOFTWARE\Electronic Arts\EA Desktop|InstallSuccessful`, matched case-insensitively and returned in Snow's
  own spelling; every other key is dropped (`RestorableEntries`). A `ClientPath` must be a drive-rooted
  (`X:\`) `.exe` path without quotes, control characters, `|<>*?` or a second colon; `InstallSuccessful` must
  be `true` or `false`. A value that fails is treated as absent, like an unknown original, so the stub is
  removed rather than left in place or replaced by the file's value. The rooted check is spelled out instead of
  `Path.IsPathRooted`, which does not know `C:\` on Linux, where the Wine path runs.

## Consequences
- A well-formed `ClientPath` taken from the backup file is still written to HKLM, so someone who can write the
  user's files can point the registered EA client at an exe of their choice; it is only run when a game asks
  for the EA client, as the user, not by Snow.
- `HasLeftover` tells the host that a stub from an earlier run is still applied.
- The EA app cannot start from the registered path while the stub is in place.

## Where
- `src/Snow.LocalServer/EaClientRedirect.cs` (`EaClientRedirect`, `Apply`, `ReadValue`, `WriteValue`, `SaveBackup`, `Original`, `Dispose`, `Restore`, `LoadBackup`, `RestorableEntries`, `BackupFile`, `NoOpExe`)
