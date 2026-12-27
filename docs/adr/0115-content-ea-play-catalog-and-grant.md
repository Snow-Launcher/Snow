# The EA Play catalog comes from SAL's gameSearch and games queries; adding a game uses grantEntitlement with the offer id

Status: Accepted

## Context
ADR 0110 shows the EA Play games that are already in the library. Users also want the whole EA Play catalog and a way
to add a game from it, as the EA app does. SAL blocks introspection and answers every unknown field with a bare
"Graphql validation error", so field names cannot be guessed live. The EA app is not installed in the user's Wine
prefix, so its JavaScript could not be read.

Two open-source EA clients filled the gap:
- The GOG Galaxy EA plugin (`melcom-creations/galaxy-integration-ea`, `src/backend.py`) lists subscription games with
  `gameSearch(filter: {gameTypes: [BASE_GAME, COLLECTION], subscriptionAvailabilitiesWithFreeToPlay: [tier]})` and then
  `games(slugs: [...], locale: "DEFAULT") { items { products { items { originOfferId availableInSubscription { slug } trialDetails { trialType } } } } }`.
  The tier slugs are the old Origin Access names: `origin-access-basic` (EA Play) and `origin-access-premier` (EA Play Pro).
- EA's service layer has the mutation and its input: `GrantEntitlementInput { offerId: String!, source: String }`. The answer has `success`,
  `entitledOfferIds`, `entitlementType` and an `errors` union (`GrantEntitlementOfferDoesNotExistError`,
  `GrantEntitlementNotQualifiedError`, `GrantEntitlementNotFreeOrNoAppropriateSubscriptionError`,
  `GrantEntitlementUpstreamConflictError`). No open client is known to call it, so nothing shows it working.

Tried live on 2026-12-03 with a standard EA Play account (read-only queries only):
- `gameSearch` with `origin-access-basic` returned 105 slugs, with `origin-access-premier` 175. Every basic slug is also
  in premier. The search includes free-to-play games (Apex Legends) and games whose only EA Play product is a trial;
  these have no product with the tier slug and drop out. `gameSearch` items have `slug`, `title` and `gameType`, but no
  `id`, `keyArt` or `packArt`.
- `games(slugs)` takes 50 slugs in under a second. Its `packArt.aspect9x16Image` and `keyArt.aspect16x9Image` are the
  same art the library uses. The vault offer of Battlefield 4 is `OFB-EAST:109552316`, the one ADR 0110 saw.
- Titles from both queries sometimes end in line breaks.
- The result: 99 EA Play offers and 167 EA Play Pro offers. Some games have a separate vault offer per tier (Dead Space
  has `EA Play Pro Edition` for Pro and the plain game for EA Play).
- Introspection (`__type`, `__schema`) is refused with "Graphql validation error".

## Decision
- `EaPlayCatalog` (Snow.Content) runs the two queries as free-form POSTs (ADR 0045), keeps the products whose
  `availableInSubscription` holds the tier slug and that are not trials, and names each by its product name. The tier
  follows the account's membership level (`PRO` gives the Pro catalog); with no membership the EA Play catalog shows.
- A catalog offer counts as in the library when the account owns that offer or any offer of the same game slug, so a
  bought copy hides the vault copy.
- Some catalog offers are only store packages: EA's legacy catalog gives them an empty `contentId`, and they have no
  builds. Battlefield 6 Standard Edition (`Origin.OFR.50.0005923`, slug `santiago`) stands for the game
  `Origin.OFR.50.0005511` (slug `glacier`), so neither offer nor slug matches. Such a package counts as in the library
  when its legacy `displayName` is the name of a game there. The name alone is not enough: Dead Space (2008) and Dead
  Space (2023) are both "Dead Space™", but each has its own content id. Checked live on 2026-12-27.
- `EaPlayVault` (Snow.App) puts membership, catalog and owned games together for the CLI now and the GUI later.
- `snow eaplay [--missing] [--pro|--standard] [--json]` lists the catalog. `snow eaplay add <game|offerId>` runs
  `grantEntitlement` with `{offerId}` only, the vault offer id from `games.products`. It refuses when the game is already
  in the library or no membership is active.
- Confirmed with a real run on 2026-12-04: adding Star Wars Battlefront (`Origin.OFR.50.0001211`) without `source`
  succeeded. EA granted the base offer plus six related offers, and the game then showed in `getPreloadedOwnedGames`
  with ownership `VAULT` (`snow games` tags it `[EA Play]`).

## Consequences
- The catalog needs one SAL call for the search and two per 50 games, which is fine for a list opened on demand. It is
  not cached.
- If EA renames the Origin Access tier slugs, the list comes back empty without an error.
- The app shows the catalog in the library and caches it (ADR 0121).

## Where
- `src/Snow.Content/Library/EaPlayCatalog.cs`
- `src/Snow.App/EaPlayVault.cs`
- `src/Snow.Cli/Commands/EaPlayCommands.cs`
- `tests/Snow.Core.Tests/EaPlayCatalogTests.cs`
