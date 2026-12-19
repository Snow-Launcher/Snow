# Server filters are a per-game panel beside the list, matched by one pure function

Status: Accepted

## Context
The server browser shows four games (BF3, BF4, Hardline, VU) whose servers carry different facts: VU servers come
only from bflist.io and have no preset, FairFight or tick rate; BF4 knows tick rates, BF3 and Hardline mostly do not;
a ping is only known after it was measured. A single filter shared by all games kept a BF4 mode or map choice when
switching to VU, where it matched nothing. A small flyout had no room for maps grouped by DLC pack. Joining a server
whose map's DLC is missing crashes the game (see 0086).

## Decision
- The "Filters" chip toggles the right pane between the selected server's details and a full-height, scrollable
  filter panel. Tapping a server, or opening one from elsewhere, shows its details again; closing keeps the filter.
  The panel's head says "n of total servers match", where n is what the list shows (filter, chip and search).
- Each game keeps its own filter in `SnowSettings.ServerFilters[game]`, saved half a second after the last change.
  The old single filter (`serverFilter` in settings.json, now `SharedServerFilter`) moves once into the slot of the
  first game the page shows, and is then removed; a picked map becomes "every other known map hidden".
- Maps are stored as the hidden ones (`HiddenMaps`), so maps Snow does not know yet (VU mods, new rotations) show.
  Multi-select chips (modes, sizes, regions, tick rates, presets) mean "any" when none is picked.
- Choices come from the game's known lists (maps from `MapNames`, BF4's tick rates, Battlelog's preset names) plus
  what the current list holds plus what the filter already picked, so a saved choice never disappears. All choice
  lists are collections updated in place, never replaced, and nothing is written back when a choice does not change.
- Ranked, PunkBuster and FairFight show for the Battlelog games and for VU only when a server reports them; tick rate
  and preset only when known for the game or present in the list.
- An unknown value passes every filter that is not set. A set filter that needs the value (a mode, region, tick rate,
  preset, Ranked/PunkBuster/FairFight on or off) hides servers that do not report it. The ping is the exception: a
  server whose ping is not measured yet still shows, as before (0092).
- "Only maps I own" counts base maps as owned; a DLC map counts when its pack (`^XP(\d+)_`) is installed according to
  the active account's DLC list, or its `Update\XpackN` folder exists and the list does not name that pack (0086).
  Until the DLC list is known (or when it cannot be had) nothing is hidden and the panel says so. The check runs
  when the panel opens or the switch is turned on.
- The sort order (players, name, map, ping) is part of the game's filter (`ServerListFilter.Sort`), so it is saved
  with it, but it is not counted on the Filters chip and Reset keeps it. Servers with friends on them stay on top
  whatever the order. BF1 and BFV report no ping, so neither the ping sort nor the ping filter is offered there.
- Each map pack is one line that opens to its maps; a pack where some maps are hidden starts open.
- The search box has two modes. Servers matches the name, map and mode only; Players matches the names on each
  server's player list, marks the player on the server page and opens the server when exactly one matches. BF1 and
  BFV lists name no players, so only server search is offered there.
- The matching is `ServerListFilter.Matches` in Snow.App, a pure function tested in Snow.Core.Tests. The CLI keeps
  its own looser `ServerFilter`.

## Consequences
- Switching games shows that game's filter; one game's choices never hide another game's servers.
- A server that does not report a value is hidden only by a filter that asks for that value.

## Where
- `src/Snow.App/ServerListFilter.cs` (`ServerListFilter`, `SharedServerFilter`)
- `src/Snow.App/SnowSettings.cs` (`ServerFilters`, `ServerFilterForAllGames`)
- `src/Snow.Gui/ViewModels/ServerFilterViewModel.cs` (`ServerFilterViewModel`, `MapGroup`)
- `src/Snow.Gui/ViewModels/ServersViewModel.cs` (`Refilter`, `SearchPlayers`)
- `src/Snow.Gui/Services/MapDlcCheck.cs` (`OwnedPacksAsync`)
- `src/Snow.Core/Game/MapNames.cs` (`Known`, `PackOf`, `PackName`)
- `src/Snow.Gui/Views/ServersView.axaml` (filter panel)
