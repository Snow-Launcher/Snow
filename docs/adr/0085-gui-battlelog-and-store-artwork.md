# Map banners, rank icons and DLC art come from fixed CDN addresses and are kept on disk

Status: Accepted

## Context
Battlelog's wide map banners are 992x164 and named by the map code as the server lists report it (`MP_Subway` ->
`mp_subway`). Hardline's files carry a hash in their names, and Hardline gets no new maps. BF3's rank icons also
carry a hash per rank; BF4's are named by rank only; Hardline has only one sprite sheet. Battlelog's CDN answers 403
to requests without a User-Agent. DLCs each have their own store artwork, even ones no longer sold. Venice Unleashed
plays BF3's maps; its custom maps have no banner.

## Decision
- `MapArtStore.Url`: BF3 and VU use `{cdn}/bf3/map_images/992x164/{code}.jpg`, BF4 `{cdn}/bf4/map_images/992x164/{code}.jpg`,
  Hardline `{HardlineCdn}/{code}-{hash}.png` from a hash table taken from Battlelog's Hardline scripts.
- `RankIconStore.Url`: BF4 `{Bf4Cdn}/r{rank}.png` up to rank 140; BF3 64x64 icons `r0`-`r45`, then service stars
  `ss1`-`ss100` (rank 46 and up, capped at `ss100`), with the hash per name taken from Battlelog's `ui.rank` template.
  No icons for Hardline.
- Both clients send `User-Agent: Snow/1.0 (+https://github.com/Snow-Launcher/Snow)`.
- Each picture is fetched once and kept under `%LocalAppData%/Snow/maps` (rank icons under `%LocalAppData%/Snow/ranks`, forever,
  since every player of a rank shares the file); a banner or icon answered with 404 or 410 is asked again after a
  day, one that failed otherwise is asked again by the next view. One load per
  key is shared by every row that shows it.
- A DLC row shows, best first, the DLC's square key art, else its cover, else its key art, from Snow's art folder;
  the store's artwork for its slug is saved there first if missing. Games and DLCs whose artwork was asked of the
  store this run are not asked again. Library covers are saved the way `snow art` saves them.

## Consequences
- New Hardline maps or BF3 ranks would need table updates (neither is expected).
- The CDN prefix (`develop-20260605`) is part of the address.

## Where
- `src/Snow.Gui/Services/MapArtStore.cs` (`MapArtStore`)
- `src/Snow.Gui/Services/RankIconStore.cs` (`RankIconStore`)
- `src/Snow.Gui/ViewModels/GameViewModel.Dlcs.cs` (DLC artwork)
- `src/Snow.Gui/ViewModels/LibraryViewModel.cs` (covers)
