# 0129 — On Linux, games Heroic or Lutris installed are offered as copies; their prefixes are not used

## Status

Accepted.

## Context

On Linux many players already have EA games from Heroic Games Launcher (added as sideloaded apps, or bought on Epic or
GOG) or from Lutris (often the EA app in its own prefix, with the games inside that prefix's `drive_c`). Snow only looked
in its own games folder, the prefixes it knows and the home folder (ADR 0120), so it offered to download those games
again. Lutris keeps its library in `pga.db` (SQLite), which Snow has no library to read; every Lutris game also has a
YAML file with the same paths. Heroic writes JSON files. Running a prefix with another Wine build can damage it
(ADR 0029), and Heroic and Lutris pick their own Wine or Proton per game.

## Decision

- When Wine is needed, Snow reads, on every install search:
  - Heroic, both `~/.config/heroic` and the Flatpak's `~/.var/app/com.heroicgameslauncher.hgl/config/heroic`:
    `sideload_apps/library.json` (`folder_name`, or the folder of `install.executable`; `is_installed: false` is
    skipped), `legendaryConfig/legendary/installed.json` (`install_path`, DLCs skipped) and `gog_store/installed.json`
    (`install_path`). The game's prefix is `winePrefix` in `GamesConfig/<app name>.json`.
  - Lutris, the `game:` section of every `*.yml` in `~/.local/share/lutris/games`, `~/.config/lutris/games` and the
    Flatpak's `~/.var/app/net.lutris.Lutris/{data,config}/lutris/games`: `working_dir`, the folder of `exe` (a relative
    `exe` is inside `prefix`) and `prefix`. `pga.db` is not read: no SQLite reader is needed for the same paths.
  - Only these flat keys are read with a small line reader; Snow takes no YAML library for it. Files that are
    missing, unreadable or broken are skipped.
- A game is matched the way `InstallLocator` matches any folder: the profile's executable must be in it. The folders
  of each found game are checked as they are, and each found prefix's `drive_c` is searched like Snow's other prefixes
  (`EA Games`, `Origin Games`, `Program Files\...`), which finds games the EA app installed in a Lutris prefix.
- What is found goes through the existing copy flow (ADR 0120): a game with a registry key needs Snow's build record
  to count as installed, so a Heroic or Lutris folder is offered as a copy. The app's install dialog shows "Use the
  copy in ...", and `snow locate <game>` prints the folder, which launcher installed it and its prefix, and the
  command to use it (`snow download <game> --out <folder>`). Using it downloads only what's missing or broken and sets
  the game up in Snow's own prefix. Games without a registry key count by their exe, as before.
- Snow never runs games in the other launcher's prefix and never changes the other launcher's files. The prefix is
  shown and searched, nothing more.

### Steam (added 2026-12-12)

- Steam is read too: `steamapps/libraryfolders.vdf` of the native, Flatpak and Snap Steam gives the library folders, and
  each library's `appmanifest_*.acf` gives `installdir`, `name` and `StateFlags`. Only folders with `__Installer` (EA's
  games) are kept. The prefix is `steamapps/compatdata/<app id>/pfx`, when it exists.
- A game whose `StateFlags` has 4 (fully installed) counts as installed without Snow's build record, because the
  manifest is Steam's own record. It shows as "Needs setup" until it is set up in Snow's prefix. A game Steam is still
  downloading is ignored.
- Every Steam game has its own prefix, so pointing Snow at one of them only ever shows that one game as registered.

## Consequences

- No second download of a game Heroic or Lutris already has; Snow and the other launcher then share the game files.
  An update or repair by Snow changes the files the other launcher runs, and the other way round.
- Saves and settings kept in the other launcher's prefix (`Documents`, `AppData`) are not moved to Snow's prefix.
- Heroic and Lutris are read on every search, a handful of small files; Snow keeps no copy of what they said.
- Games Heroic or Lutris put somewhere else than these files say, and Lutris games known only to `pga.db`, aren't
  found. On Windows nothing changes.

## Where

- `src/Snow.Core/Platform/OtherLaunchers.cs` (`Find`, `ParseHeroicSideload`, `ParseLegendaryInstalled`,
  `ParseGogInstalled`, `ParseHeroicPrefix`, `ParseLutrisGame`, `YamlSection`)
- `src/Snow.Core/Platform/IWineEnvironment.cs` (`OtherLauncherGames`)
- `src/Snow.Core/Game/InstallLocator.cs` (`LocateBySearch`, `SearchRoots`, `OtherLauncherHolding`)
- `src/Snow.Cli/Commands/LibraryCommands.cs` (`LocateAsync`)
- `tests/Snow.Core.Tests/OtherLaunchersTests.cs`, `tests/Snow.Core.Tests/Fixtures/OtherLaunchers`
