# Ownership comes from three SAL sources, and game metadata from EA's legacy catalog instead of hardcoded profiles

Status: Accepted

## Context
EA exposes what an account owns in several ways, none complete on its own:
- `getPreloadedOwnedGames` lists the PC games and add-ons that EA's downloader serves, each with the `offerId` that
  drives everything after it (legacy catalog defs, builds, the download URL). It leaves out games bought on another
  store, such as Steam copies of The Sims 4, Battlefield V and Battlefield 1.
- `sdkEntitlements` returns all of the account's entitlements, including third-party (Steam-linked) ones. It resolves
  `me` from the Bearer token, so no user id is needed, and it is paged. It does not return an entitlement source.
  The old Origin REST endpoint `ecommerce2` is sunset and answers 404.
- The legacy catalog (`getLegacyCatalogDefs` / `legacyOffers`) holds the Origin-era install definitions for an offer:
  `contentId` (Battlefield 3 is `71067`), `primaryMasterTitleId`, `executePathOverride`, `installationDirectory`,
  `executeParameters`, `multiplayerId` and the install/manifest paths. It also tells which offers are full games.

The one piece of game metadata EA does not publish is the Battlelog state codename.

## Decision
- `EntitlementService` reads `getPreloadedOwnedGames` for downloadable games and add-ons (`OwnedGame.BaseTitle`
  names the game an add-on belongs to).
- `SdkEntitlementsService` reads `sdkEntitlements` 100 at a time until a page comes back short; it answers a game's
  LSX `QueryEntitlements` live. `EntitlementSource` is left empty because the query does not return it.
- `OtherStoreGames` takes the entitlements that `getPreloadedOwnedGames` left out and keeps the offers the catalog
  marks as full games, skipping trials and betas (any of an offer's rows can say so).
- `GameCatalog` resolves a game's install and launch metadata from the legacy catalog at runtime instead of
  hardcoding it in a game profile. The Battlelog codename stays with Snow's Battlelog code.
- `GameCatalogCache` stores each resolved entry under `%LocalAppData%\Snow\catalog` by game alias, so commands that need
  a game's metadata keep working offline after the first online resolve, as the EA app caches its catalog.
  A game asked for by its store slug (a Steam copy's `battlefield-hardline`) gets the same profile from the cache as
  online, so BF3, BF4 and Hardline keep their aliases (`bf3`, `bf4`, `bfh`). Until 10 Dec 2026 a cached Steam copy
  came back with its slug as its id, and the Servers tab, which asks for `bf3`/`bf4`/`bfh`, dropped it.
- `ContentService` resolves offer -> builds (`availableBuilds`, the LIVE one or else the first) -> signed CDN URL
  (`downloadUrl`; without a build id EA returns the LIVE build). The URL carries a short-lived `verify` token.
- `GameArtService` reads store artwork through SAL `GameImages` by store slug.

## Consequences
- Steam-owned games have no slug in EA's data; see the issue about guessed slugs.
- `snow entitlements --names` can only name PC offers: EA resolves catalog names for PC offers only.
- `snow catalog` exists as a probe to show what the catalog provides compared to what a profile would hardcode.
- A cached catalog entry can go stale if EA changes an offer's install definition; it is refreshed on the next
  online resolve.

## Where
- `src/Snow.Content/Library/EntitlementService.cs`
- `src/Snow.Content/Library/SdkEntitlementsService.cs` (`GetAsync`)
- `src/Snow.Content/Library/OtherStoreGames.cs`
- `src/Snow.Content/Library/GameCatalog.cs`, `GameCatalogCache.cs`, `Models.cs` (`LegacyOffer`)
- `src/Snow.Content/Library/ContentService.cs`
- `src/Snow.Content/Library/GameArtService.cs`
- `src/Snow.Cli/Commands/LibraryCommands.cs` (`CatalogAsync`, `EntitlementsAsync`)
