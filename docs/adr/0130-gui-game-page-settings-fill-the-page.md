# A game page without servers, battles or DLC shows its settings as cards across the page

Status: Accepted

## Context
A game page has a wide left column for "Your servers", "Recent battles" and DLC, and a 340 px column on the right for
the game's settings, files, shortcuts and Wine setup. Only Battlefield 3, 4 and Hardline have servers and battles, so
for most games (Battlefield 2042, The Sims 4) the left column was empty and every setting was squeezed into the narrow
right one. The Wine section suffered most: its runner choice and prefix path wrapped line by line.

## Decision
- The settings are four groups: Game (language, launch via Steam, cloud saves), Files (install folder, Repair, Move,
  Uninstall), Shortcuts and Wine. A group with nothing to show is hidden.
- When the left column has content (`HasMainContent`: a server browser or DLC), the groups stay in the right column,
  one under another, as before.
- When it has none, the groups span the whole width as cards in an `AdaptiveGrid`: two or three side by side on a wide
  window, stacked on a narrow one. Cards in a row are equally tall (`AdaptiveGrid.StretchRows`).
- Files shows the install folder itself, with a button that opens it, in place of the "Open game folder" link.

## Consequences
- Battlefield pages keep their layout; their settings now have the same headings as the cards.
- A game whose DLC list loads later switches from cards to the right column once the DLC arrives.

## Where
- `src/Snow.Gui/Views/GameView.axaml`
- `src/Snow.Gui/ViewModels/GameViewModel.cs` (`HasMainContent`, `HasGameSettings`, `InstallFolder`)
- `src/Snow.Gui/Controls/AdaptiveGrid.cs` (`StretchRows`)
