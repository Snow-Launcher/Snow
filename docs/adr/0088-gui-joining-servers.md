# Joins run through a join card that follows each step, with checks before anything starts

Status: Accepted

## Context
Battlelog's launch bar shows a join's steps; Snow replaces it with its own join card. Under Wine the game's own state
cannot be read, so Snow only sees the game's process and, later, Battlelog listing the player on the server.
Battlelog keeps one queue per player: joining elsewhere while queued gives up that place. Battlefield crashes (a black
screen) when it loads a map it does not have. Battlelog's status of a player can lag a moment behind. A friend may
have moved to another server between the click and the join.

## Decision
- `JoinStatusViewModel.RunAsync` runs a join with the card following it: finding the player, reserving a spot, the
  queue and the place in it ("Position 3 of 5"), the game starting, connecting, loading the level, in game. After the
  start, the steps come from the game's process, then Battlelog listing you on the server.
- Cancel (or "Leave queue") works until the game has its reservation. Joining elsewhere while queued is asked first.
- Each join gets its own `JoinReporter`, so a join that was replaced (still winding down and leaving its queue)
  cannot mix its steps into the next card. Joins started from elsewhere (Battlelog's site) are not shown.
- The join's cancellation source is released when the run ends; nothing may cancel it after that (cancelling it from
  `Close` crashed the app).
- Before anything starts: the map DLC check (see the map DLC ADR), then the server password (`ServerPasswords`). A
  typed password is kept only in memory for the app's run, offered again next time, and never written to disk. When
  the player moved to another server, the password is not passed on.
- Joining a player goes through their Battlelog profile (where they are and their soldier), landing in their squad
  when there is room, else anywhere on their server. When Battlelog's player list already named their soldier, no
  lookup is needed; else Battlelog's player list of the server is asked, and only then the player's profile, again after
  0.5, 1 and 2 s while it shows nothing. VU has no profiles: the join goes to the server.
- A server is "yours" while the game runs and Snow knows it is on it, unless a player list of that server that was
  read after the fact does not name you. Join is disabled on your server, with the reason as its tooltip.
- While the join card is up, only warnings get a status message of their own.

## Consequences
- The card's later steps under Wine depend on Battlelog noticing the player.

## Where
- `src/Snow.Gui/ViewModels/JoinStatusViewModel.cs` (`JoinStatusViewModel`)
- `src/Snow.Gui/Services/JoinReporter.cs` (`JoinReporter`)
- `src/Snow.Gui/Services/ServerPasswords.cs` (`ServerPasswords.AskAsync`)
- `src/Snow.Gui/ViewModels/ServersViewModel.cs` (`JoinPlayerAsync`)
- `src/Snow.Gui/ViewModels/FriendsViewModel.cs` (friend join)
- `src/Snow.Gui/ViewModels/MainViewModel.cs` (status during joins)
