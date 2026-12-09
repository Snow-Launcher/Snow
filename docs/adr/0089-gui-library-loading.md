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
- A refresh never loses a game only because a lookup failed. When the lookup of games from other stores fails (often
  EA blocking Snow for too many requests), the games from other stores already on screen, or in the last run's copy,
  stay, with a quiet note. A game whose details couldn't be looked up keeps the details it had. Until 9 Dec 2026 such
  a refresh dropped a Steam-only player's Battlefield games, and the server list lost its game in the middle of a load.
- `LibraryViewModel.CleanName` drops ™/® and a trailing "Digital Deluxe", "Game of the Year", "Year N" or single-word
  "... Edition" (letters only, so "Battlefield 4" keeps its 4).
- Play on a cover starts the game with its default launch profile, or queues the install.

## Consequences
- The library may briefly show games no longer owned until EA answers.

## Where
- `src/Snow.Gui/ViewModels/LibraryViewModel.cs` (`LibraryViewModel.LoadAsync`, `KeepKnown`, `CleanName`)
