# Games are resolved from EA's catalog, seeded by a short alias list

Status: Accepted

## Context
Everything about a game (content id, exe, registry location, display name, install folder, master title id) is in
EA's catalog; the CLI only needs a shorthand alias and the store slug that finds the owned offer. EA's download
library omits some entitled games, notably Steam-linked copies (entitled but not EA-downloadable): BFV (entitlement
group `BF19PC`, `DEFINITIVE_PACK` + `ONLINE_ACCESS`) and The Sims 4 (group `THESIMS4PC`, base offer
`OFB-EAST:109552299`). Battlelog's state stream expects a game tag (VENICE,
WARSAW, OMAHA-MAINLINE); the EA app's `/game/status` is keyed on the master title id. Battlelog names maps by code
per game, and some codes mean different maps in different games (`XP1_001` is Strike at Karkand in BF3, Silk Road in
BF4); a server's rotation lists codes only; VU plays BF3's maps.

## Decision
- `KnownGames` holds alias, slug and an optional entitlement group used only as a fallback when the slug lookup
  misses. The other listed titles (NFS Most Wanted, NFS Rivals, MoH Pacific Assault, BF1942, PvZ) are Origin-SDK
  titles without anti-cheat that resolve from the download library directly.
- `GameProfile` is built at runtime from the catalog, `KnownGames` and `BattlelogGames`; `InstallFolder` is the
  catalog's `installationDirectory`.
- Map names are a per-game table keyed by code, BF3's also used for VU.

## Where
- `src/Snow.Core/Game/KnownGames.cs` (`KnownGame`, `KnownGames`)
- `src/Snow.Core/Game/GameProfile.cs` (`GameProfile`)
- `src/Snow.Core/Game/MapNames.cs` (`MapNames`)
