# 0157: Battlefield 6 and REDSEC are two games on one installation

## Context
Checked live on 2026-12-27. EA's store has two collections, Battlefield 6 (slug `santiago`) and the free Battlefield
REDSEC (slug `granite`). Neither has a download. Both stand for the game `Origin.OFR.50.0005511` (slug `glacier`), which
the owned-games list calls "Battlefield 6". What an account may play shows in its extra content: `multiplayer-content` and
`single-player-content` for Battlefield 6, `granite-content` for REDSEC.

## Decision
- `GetOwnedGamesAsync` also asks for the extra content when `glacier` is owned, and `SharedBattlefield` splits it into
  "Battlefield 6" (when a Battlefield 6 part is there) and "Battlefield REDSEC" (when its part is there). Without the REDSEC
  part, or when that query fails, the list stays as EA sent it.
- Both entries keep the slug `glacier` and the offer, so they share the profile, installation, updates and session.
  `StoreSlug` (`granite`) only tells the tiles apart and picks the cover.
- REDSEC never counts as an EA Play game, although EA grants it through the vault along with Battlefield 6: it's free. It doesn't
  count as bought either (`IsBought`), or it would hide a Battlefield 6 bought on Steam, which has the same master title.
- With REDSEC only, no owned game is called "Battlefield 6", so the EA Play package (ADR 0115) stays in the list.
- An owned offer with the trial type `PLAY_FIRST_TRIAL` is labelled "EA Play trial". Its ownership is `PURCHASE`, not
  `VAULT`, so it isn't blocked when the membership ends; EA decides that. `UNGATED_TRIAL` (FC 27 Lite) gets no label.

## Consequences
- Both tiles start the same program; the mode is picked in the game's menu.
- The case with REDSEC only is built from the data of an account that has both, not checked with a real one.

## Where
- `src/Snow.Content/Library/SharedBattlefield.cs`, `EntitlementService.cs`, `Models.cs`
- `src/Snow.Gui/ViewModels/LibraryViewModel.cs`, `GameTileViewModel.cs`
