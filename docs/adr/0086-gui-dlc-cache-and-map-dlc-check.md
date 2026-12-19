# DLCs are cached per game, and a join checks the map's DLC pack first

Status: Accepted

## Context
EA's DLC list for a game takes a while to load, but whether a DLC is installed can be read from the game's files.
DLC maps are named by their pack: `XP0_Metro` is BF4's Second Assault, `XP2_Skybar` BF3's Close Quarters. Each pack
lives in the game's `Update\XpackN` folder, which is also how Snow's DLC list identifies them. Some packs are part
of an edition and absent from the DLC list (BF3 Limited Edition's Back to Karkand). Battlefield crashes when it loads
a map it does not have. VU plays BF3's maps.

## Decision
- `DlcCache` keeps each game's DLC list as last asked of EA on disk, so a game page shows it at once; the installed
  state is read from the files every time. EA is asked again once per run and game, in the background, with later
  callers sharing the answer. After an install or uninstall only the files are read again.
- `MapDlcCheck.ConfirmAsync` matches the map against `^XP(\d+)_`, looks for a DLC whose check file is under
  `Update\XpackN\`, and if none is listed accepts an existing `Update\XpackN` folder. For packs you do not own, names
  come from a built-in table. A missing DLC offers: install it (queued in Downloads), join anyway, or cancel.
- BF3 1.6.0.1 ships every expansion map in its own `Data\Win32\Levels`. A map found there (`.toc` and `.sb`) is
  never warned about, whoever installed or updated the game and whether or not the DLC is owned. The filter counts its
  pack as owned too.
- When the DLC list cannot be had (not kept, and EA cannot be asked), an existing `Update\XpackN` folder still
  counts; otherwise, as when the game cannot be resolved, the user is told the check could not run and chooses
  between cancel and join anyway. A cancelled join stops the check.
- The pack rule and the built-in pack names live in `MapNames` (`PackOf`, `PackName`), shared with the server
  filter's "Only maps I own" (`MapDlcCheck.OwnedPacksAsync`, see 0096).
- Pack names are cleaned of "Battlefield N™:" prefixes ("Battlefield 3™: Close Quarters" -> "Close Quarters").

## Consequences
- A join to a DLC map can be stopped before the game starts instead of crashing it.

## Where
- `src/Snow.Gui/Services/DlcCache.cs` (`DlcCache`)
- `src/Snow.Gui/Services/MapDlcCheck.cs` (`MapDlcCheck`)
- `src/Snow.Core/Game/BaseGameMaps.cs` (`Has`, `Packs`)
- `src/Snow.Core/Game/MapNames.cs` (`PackOf`, `PackName`)
- `src/Snow.Gui/ViewModels/GameViewModel.Dlcs.cs` (DLC rows)
