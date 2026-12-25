# The website keeps quick filters visible and the rest behind a Filters button

Status: Accepted

## Context
The website's server list had four chips and two unlabelled dropdowns wrapping over three rows, and no way to filter
by mode, map or size. Regions arrive under several codes for one place (`NAm`, `NA`, `US`). A saved region with no
servers in the current list still filtered while its dropdown said "All regions". bflist.io reports no rank for
Venice Unleashed players and often no ping.

## Decision
- With players, Not full, No password and Favourites stay visible. Mode, map, region and server size open with the
  Filters button, which shows how many of them are set.
- Mode and map are remembered per game, everything else for all games. A saved choice stays in its dropdown even when
  the current list has no server for it.
- Regions are compared by their name (`regionName`), not their code.
- Reset returns to the defaults and keeps the sort order. An empty list offers "Show all servers".
- A missing rank or ping shows a dash. Rank 0 is a real rank and stays.
- The app's game tabs use the website's short names (BF3, BF4, BFH, BF1, BFV, VU), with the full name as the tooltip.

## Where
- `website/js/servers.js` (`visible`, `renderFilters`, `clearFilters`)
- `website/js/sources.js` (`regionName`)
- `src/Snow.Gui/ViewModels/ServersViewModel.cs` (`Names`)
