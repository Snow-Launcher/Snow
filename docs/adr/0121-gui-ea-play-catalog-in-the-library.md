# The library can show the EA Play games not added yet; adding one is a separate click before Install

Status: Accepted

## Context
ADR 0115 added `snow eaplay` and `snow eaplay add`, but the app showed only EA Play games already in the library
(ADR 0110). Users want to see what their membership covers where they pick games. The catalog has about 100 (EA Play)
or 170 (EA Play Pro) offers and takes one SAL search plus one query per 50 games. Adding a game runs
`grantEntitlement`, which changes the EA account, so it must not happen as a side effect of Install.

## Decision
- An "EA Play" switch at the top right of the library, next to the filters, stored as the setting `eaPlayInLibrary`
  (off by default, also `snow settings eaPlayInLibrary on|off`). It only shows when the active account has EA Play or
  EA Play Pro; the library checks that on each load through `EaPlayMembership`, which keeps a membership for 12 hours
  (or until it ends) but "no membership" for only 5 minutes, so a membership bought meanwhile counts at the next load
  instead of the vault games staying blocked for half a day. It writes `subscriptions.json` through a `.tmp` file and
  a move, so a crash mid-write doesn't lose every account's answer.
  Offline with nothing saved, the answer is "no membership" and vault-only games show as ended until EA answers;
  telling "unknown" apart would need a third state through `EaPlayMembership`, the library, tiles and the CLI, so it
  is left open for now.
  It used to be a row in Settings, away from the games it changes.
- When on, the library adds a tile for each catalog game of the active account's tier (`EaPlayVault.TierOf`) that no
  signed-in account has yet: `EaPlayVault.ToShow` drops offers marked in the library and slugs any library tile has,
  and keeps one offer per game slug (the shortest name). These tiles come after the owned games, carry the usual
  "EA Play" badge, read "Not in your library", and fetch cover art by slug like other tiles. They are not saved in
  the library snapshot.
- The filter bar gets an "EA Play" segment (owned EA Play games plus these tiles) while catalog tiles are shown. The
  library has no search box, so there is nothing else to filter.
- The tile's hover button and the game page's main button say "Add to library" (plus icon). Only that click runs the
  grant. `EaPlayVault.AddAsync` (shared with `snow eaplay add`) checks the membership and the owned list first. After a
  grant the library reloads, the game page switches to the owned tile, and the normal Install dialog opens; Cancel
  there leaves the game added but not installed.
- `EaPlayCatalogCache` keeps each tier's catalog in `catalog/ea-play/<tier>.json` for a day and in memory for the
  session; when EA can't be reached it uses an older copy. Clear cache removes it. The CLI still asks EA every time.
- `VaultGame.PackageOf` is required in the saved copy, so a copy from before 0.3.2, which can't say that Battlefield 6
  Standard Edition is just a package, is fetched again instead of being used for up to a day.

## Consequences
- Turning the setting on reloads the library; turning it off drops the tiles without asking EA.
- The first time, covers for 100+ games are fetched one by one in the background.
- A game EA adds with a delay may not show as owned right after the grant; Snow says it shows once EA lists it.

## Where
- `src/Snow.App/EaPlayVault.cs` (`ToShow`, `AddAsync`, `CatalogAsync`, `VaultAdd`), `src/Snow.App/EaPlayMembership.cs` (`IsFresh`),
  `src/Snow.App/SnowSettings.cs`
- `src/Snow.Gui/Services/EaPlayCatalogCache.cs`, `src/Snow.Gui/ViewModels/LibraryViewModel.cs`, `GameTileViewModel.cs`,
  `GameViewModel.cs`, `src/Snow.Gui/Views/LibraryView.axaml`, `GameView.axaml`
- `src/Snow.Cli/Commands/EaPlayCommands.cs`, `src/Snow.Cli/Commands/SettingsCommands.cs`
- `tests/Snow.Core.Tests/EaPlayCatalogTilesTests.cs`, `tests/Snow.Core.Tests/EaPlayMembershipTests.cs`
