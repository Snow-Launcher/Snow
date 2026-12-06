# On Linux games go to ~/Games/Snow and prefixes to ~/Games/Snow/Prefixes; Install asks where first

Status: Accepted

## Context
Snow installed games into the prefix's `drive_c/Program Files/EA Games` and kept its default prefixes at
`~/Games/Snow`, `~/Games/Snow-Proton/pfx` and `~/Games/Snow-umu` (ADR 0029). Games inside a prefix are lost when the
prefix is deleted or rebuilt, are hard to find, and are tied to that prefix's runner. Heroic and Lutris keep game
files and prefixes apart (`~/Games/Heroic/<game>` and `~/Games/Heroic/Prefixes/<game>`). Each runner still needs its
own default prefix: running a prefix with another Wine build can damage it (ADR 0029). A game outside the prefix
reaches Wine as `Z:\...` through `Wine.ToWindowsPath`; touchup, PunkBuster, the game's registry entry, uninstall,
moving and Venice Unleashed already use it. The license file (`ProgramData`), PunkBuster's services (`windows`),
DXVK and cloud-save roots are prefix files, not game files. Install was one click on the game page, followed by a
question about DLCs; the folder could only be changed in Settings or with `snow download --out`.

## Decision
- On Linux (Wine needed), the layout is:
  `~/Games/Snow/<game folder>` for games, `~/Games/Snow/Prefixes/{wine,proton,umu}` for each runner's default
  prefix, `~/Games/Snow/Prefixes/<game id>` for a game's own prefix (`GamesLayout`). The Proton default is no longer
  named `pfx`, so ADR 0117's `pfx -> .` link applies to it.
- Old defaults win while they're in use: a runner whose old default prefix exists and whose new one doesn't keeps
  the old one (`~/Games/Snow` counts only with a `system.reg`). When `~/Games/Snow` is an old Wine prefix (it has
  `system.reg` and no `Prefixes` folder), the whole old layout stays: old prefix names, games in the prefix's
  `drive_c`, and own prefixes in `~/Games/Snow-Prefixes/<game id>`, so nothing lands in a prefix's root. Games never
  go to `~/Games/Snow` while it has a `system.reg`. `KnownPrefixes` lists old default prefixes that still exist.
- `InstallLocator.DefaultDirectory` without a `gamesDir` setting uses `~/Games/Snow/<folder>`; the install search
  checks that folder first. Windows is unchanged.
- The app's Install (game page and library tile) opens a dialog: the install folder with free space on its drive
  and "Change ..." (picking the game's own folder name uses it as is, any other folder gets the game folder inside),
  "Use this folder for new games" (saves `gamesDir`, shown only when the parent differs), and a DLC checkbox once
  the owned DLCs are known (it replaces the separate DLC question). The game's size isn't shown: it is known only
  after reading the archive index, which the download does anyway.
- Linux only, a collapsed "Advanced" section offers the runner, the Proton build and the prefix: "Shared
  (recommended)" (the runner's shared prefix, as a game override with no prefix does), "Own prefix for this game"
  or "Custom folder ...". It starts from the game's saved setup; only a change from that writes a game override,
  through `WineSetup.SetGame`, on Install (Cancel writes nothing). The Proton list and runner texts come from
  `WineSetupViewModel`.
- The job carries a folder only when the user changed it, so an unchanged old-layout install still lands in the
  `drive_c` of the prefix chosen in the dialog.
- With nothing saved, the runner is umu: Snow downloads umu-launcher and GE-Proton itself, while plain Wine has to be
  installed first. The app offers "umu (recommended)" and "System Wine". The plain Proton runner only appears
  when it is already saved: it runs Proton without Steam's runtime, where PunkBuster's service fails to start, and
  Snow would find umu's own GE-Proton and offer it as "Steam's Proton" on machines without Steam. umu runs any
  Proton build inside the runtime, so a particular Proton is picked in umu's Proton list.
  `snow wine set runner proton` still works, and a saved runner is kept.
- Snow decides what is installed the way Steam and the EA app do: from its own record, not from finding the exe.
  `__Installer/snow-build.txt` (the build record, kept in the game folder so it moves with the game) gets an
  `unfinished=install` or `unfinished=update` line when an install, update or repair starts; recording the new
  build, or the end of an install, removes it. An unfinished install doesn't count: Install continues it and keeps
  the files already there. An unfinished update keeps the game but blocks launching (`UnfinishedUpdate`), shows
  "Finish update", and the next update checks every file when the build didn't change. The registry still counts
  for games other launchers installed: their installer finished, and it only knows that the installer ran once,
  so it can't be the record for Snow's own work. A copy found only by searching counts only if it has Snow's record,
  for games with a registry key; otherwise the install dialog offers it ("Use this copy", which downloads only what's
  missing or broken and runs setup). Games without a registry key still count by their exe.

- Reset prefix (Settings, Wine, and a game's page) moves the prefix aside to `<prefix>-old-<date>-<time>` instead of
  deleting it, so saves and settings kept in it survive until the user deletes the old folder. Snow then queues Setup
  for every installed game that uses the prefix; Setup creates the new prefix. It refuses while a game runs, while any
  process has the prefix as `WINEPREFIX` (or `STEAM_COMPAT_DATA_PATH`), when a game's files lie inside the prefix (the
  old layout), and for the home folder.
- A reset prefix keeps its path, so Snow doesn't remember "EA client stub applied" by path alone: before a start it
  checks that the stub's backup file is still in the prefix and applies the stub again when it isn't. Without the
  stub Hardline said its account "does not have access to the installed language" after a reset (`EaClientStubs`).

## Consequences
- New games survive deleting or switching a prefix; after a switch they need Repair or `snow setup` to register in
  the new prefix (ADR 0117), as before.
- Users with old default prefixes see no change until they remove them; mixed setups (old umu, new Wine) are fine.
- Games outside the prefix rely on Wine's `Z:` mapping of `/`; a prefix with `Z:` removed can't reach them.
- A game folder copied in by hand, with no record and no registry entry, shows as not installed until it goes through
  the install dialog once.
- Under umu the game folder must be visible inside the Steam Linux Runtime container; `~` is, other mounts may not
  be.

## Where
- `src/Snow.Core/Platform/GamesLayout.cs` (`GamesLayout`), `src/Snow.Core/Platform/WineConfig.cs` (`DefaultPrefix`, `KnownPrefixes`)
- `src/Snow.Core/Platform/IWineEnvironment.cs` (`GamesRoot`), `src/Snow.Core/Game/InstallLocator.cs` (`DefaultDirectory`, `LocateBySearch`, `FindCopy`), `src/Snow.Core/Game/InstalledBuild.cs` (`Begin`, `Finish`, `Unfinished`)
- `src/Snow.Core/Platform/WineSetup.cs` (`SetGame`), `src/Snow.App/Launch/UnfinishedUpdate.cs`, `src/Snow.App/Install/GameUpdates.cs`
- `src/Snow.Core/Platform/PrefixReset.cs`, `src/Snow.Gui/Services/PrefixSwitchQuestion.cs` (`ResetAsync`)
- `src/Snow.Gui/ViewModels/InstallDialogViewModel.cs`, `src/Snow.Gui/Services/InstallQuestion.cs`, `src/Snow.Gui/Views/MainWindow.axaml`
