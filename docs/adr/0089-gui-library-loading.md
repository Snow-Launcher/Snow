# The library shows the last run's copy at once and refreshes from EA in the background

Status: Accepted

## Context
EA's library answer takes several seconds. Games bought on other stores have no EA slug and must be looked up one by
one. Store names carry trademark marks and editions ("Battlefield 3™ Limited Edition", "... Elite Edition") while the
library should show the game.

## Decision
- The last library is kept on disk; a start shows it at once, then EA's answer replaces it in the background, then
  covers load and installed games are checked for updates. Tiles keep what is already known of the same game (covers,
  update state). If EA cannot be reached and a previous library is on screen, it stays; otherwise the reason shows.
- Games bought on another store are looked up in parallel.
- `LibraryViewModel.CleanName` drops ™/® and a trailing "Digital Deluxe", "Game of the Year", "Year N" or single-word
  "... Edition" (letters only, so "Battlefield 4" keeps its 4).
- Play on a cover starts the game with its default launch profile, or queues the install.

## Consequences
- The library may briefly show games no longer owned until EA answers.

## Where
- `src/Snow.Gui/ViewModels/LibraryViewModel.cs` (`LibraryViewModel.LoadAsync`, `CleanName`)
