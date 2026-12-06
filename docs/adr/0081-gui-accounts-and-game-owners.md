# The library spans every signed-in account, and the owning account is made active before a game is used

Status: Accepted

## Context
A user can have several EA accounts signed in, each owning different games. A download belongs to the active
account. Games that talk to Snow as the EA app over LSX (BF4, Hardline, ...) cannot follow an account switch while
they run. Venice Unleashed runs on Battlefield 3's files and account. Account slot ids can be reused by another
account after a sign-out. EA's player search does not return the signed-in user.

## Decision
- The library shows every account's games together, the active account's first; a game shows once and knows which
  accounts own it. The active account's library must load; another account's that fails (signed out) is left out.
- Before a game starts, joins or downloads, `GameOwners.EnsureAsync` makes an account that owns it the active one
  (asking which when several do). VU is checked as BF3. A game no account is known to own goes ahead unchanged.
- No switch while a game is starting or joining (`GameOwners.Starting` is held until it runs), and no switch while a
  download, update or repair runs or waits, since it would carry on with the other account.
- Switching while an LSX game runs is asked first.
- Account rows treat a renewable token as valid (it is renewed on use, as the CLI does). Account pictures are kept
  per persona, not per slot id, and fetched with that account's own token. The user's own picture is looked up by pd.
- Account changes are counted, so a picture still loading for the previous account is dropped. Account rows are
  built first and swapped in at once, so two overlapping loads cannot interleave.

## Consequences
- Starting someone else's game may switch accounts and restart the host.
- A switch can be refused (cancelled, downloads queued), and the game then does not start.

## Where
- `src/Snow.Gui/Services/GameOwners.cs` (`GameOwners.EnsureAsync`, `Starting`)
- `src/Snow.Gui/ViewModels/LibraryViewModel.cs` (account merge)
- `src/Snow.Gui/ViewModels/SettingsViewModel.cs` (`SwitchAsync`, account rows, `AccountAvatarAsync`)
- `src/Snow.Gui/ViewModels/MainViewModel.cs` (account change counter, own avatar)
