# Games are resolved from owned entitlements and EA's catalog, cached for offline launches

Status: Accepted

## Context
Users name games by alias (bf3, sims4), store slug or part of a name. Battlelog may post an offer id with a qualifier
(`OFB-EAST:123@subscription`) for the owned `OFB-EAST:123`, or another edition listed in the title's `/game/status`.
Games bought on Steam are not in EA's download library, but EA's catalog still knows their offer and EA serves their
download; for them the entitlement group's `ONLINE_ACCESS` entitlement is the base game. Catalog lookups done one after
another took seconds, which an account switch waits on.

## Decision
- Matching ignores spaces, dashes, ™/® and case. An exact slug wins, then an exact match among EA and Steam games, then
  a loose contains-match across both; several hits are returned as candidates so the caller asks instead of guessing.
- Offer ids are compared on the part before the `@` qualifier, and every edition id Battlelog may post maps to the owned
  game.
- For a Steam copy the `ONLINE_ACCESS` entitlement's offer is resolved.
- Resolved catalog entries are cached on disk so launching works offline; catalog lookups for many games run at once.
- Any owned game gets a profile; a KnownGames seed only adds what the catalog lacks.
- A game resolved by its store slug (a Steam copy comes in as `battlefield-4`) takes the KnownGames id of that slug
  (`bf4`), so it counts as that game everywhere: the server list, Battlelog joins, owners. Before, it kept the slug as
  its id and a Steam-only Battlefield owner had no servers (`GameResolver.Seed`).

## Consequences
Launches work offline after the first online resolution.

## Where
- `src/Snow.App/GameResolver.cs` (`GameResolver`)
