# EA Play games come from the owned list with ownership VAULT and are blocked once the membership ends

Status: Accepted

## Context
EA Play games are not a separate list. Once a game is in a subscriber's library, `getPreloadedOwnedGames` returns it like
a bought game, with `gameProductUser.ownershipMethods: ["VAULT"]`. When the subscription started, EA added some vault
copies by itself: The Sims 4, its EA Play Edition, and a second Battlefield 4 offer (`OFB-EAST:109552316`) next to the
bought one (`OFB-EAST:109552154`). Other values of the enum are `PURCHASE`, `ENTITLEMENT_GRANT`, `STEAM`,
`STEAM_VAULT`, `XGP_VAULT`, `EPIC_VAULT` and more.

The EA app adds further vault games with the `grantEntitlement(input: GrantEntitlementInput!)` mutation. Its input
fields are not in the EA app's cache, and SAL hides validation details, so Snow does not call it.

The OOA license server issues a license for a vault-only game in the same way as for a bought one: the license for
The Sims 4 (`1011164`) came back for the subscriber with only `GrantTime` and `StartTime`, and no end time. The
license does not stop the game when the membership ends. The EA app stops it at launch
(`launchEnforcements`, "Launch request denied SubscriptionExpired").

## Decision
- `OwnedGame.IsVault` is true when every ownership method is `VAULT`. `STEAM_VAULT` and `XGP_VAULT` are left out,
  because `EaPlayMembership` reads only EA's own subscriptions.
- When one game has a bought offer and a vault offer, the bought offer wins (`OwnedGame.OwnedFirst`). This applies to
  slug lookups, profiles, the catalog cache and Battlelog's offer map, so the cached profile never points at an offer
  that ends with the membership.
- `OtherStoreGames` ignores vault titles when it decides whether a Steam copy is already owned.
- A game is "EA Play" only if no account has bought it, in the store or on Steam. Its access lasts until the end date
  of its account's `EaPlayMembership`, and needs the vault entitlement to be `ACTIVE`. The library saves that date, so
  an ended membership shows offline too.
- An ended EA Play game shows "EA Play ended" and the reason, and Snow refuses to install or start it. `snow games`
  tags vault offers `[EA Play]` or `[EA Play ended]`.

## Consequences
- Games from the vault that are not yet in the library do not show in the library. `snow eaplay` lists them and
  `snow eaplay add` adds one (ADR 0115).
- What EA does to vault entitlements when a membership ends is not yet seen. Snow blocks them either way.

## Where
- `src/Snow.Content/Library/Models.cs` (`OwnedGame.IsVault`, `IsEntitled`, `OwnedFirst`)
- `src/Snow.Content/Library/OtherStoreGames.cs`
- `src/Snow.App/EaPlayAccess.cs`, `src/Snow.App/GameResolver.cs`
- `src/Snow.Gui/ViewModels/LibraryViewModel.cs`, `GameTileViewModel.cs`, `GameViewModel.cs`
- `src/Snow.Cli/Commands/LibraryCommands.cs` (`ListGamesAsync`)
