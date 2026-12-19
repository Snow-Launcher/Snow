# Servers have one id that is always set; players carry their state

Status: Accepted

## Context
`GameServer.Guid` was the key for the selected server, favorites, recent, caches, friends, the site API and the
CLI's numbered lists, but it held different things: Battlelog's GUID (BF3, BF4, Hardline), VU's GUID, the gateway's
GUID (BF1), the gateway's game id (144 of 154 BFV servers have no GUID), or nothing for a bflist server without a
GUID. Servers without one shared the empty key, so they could not be favorited or found again, and their details
shared one cache entry. Battlelog lookups (show page, `getPlayersOnServer`, keeper snapshots, joins) used the same
field and ran with ids Battlelog never issued.

Players had no state. Team 0 meant joining, spectating, queued, or "Battlelog's list, which has no teams", and the
desktop app, the CLI and the site API each guessed which. Battlelog's roster was matched to players by name only.

## Decision
- `GameServer.Id` is always set: the Battlelog or VU GUID, otherwise EA's game id (BF1, BFV), otherwise `ip:port`.
  `GameServer.IdKind` says which. Everything that identifies a server uses `Id`.
- `GameServer.Guid` is set only when `IdKind` is `Guid`. Battlelog's pages, rosters, keeper snapshots, the Battlelog
  link and joins use it, and are skipped or refused without it (`ServerBrowser.CanJoin`).
- Saved favorites and recent servers keep their JSON name `guid`; the stored values already equal the new ids, so no
  migration. Entries without an id are dropped when loading. Entries of the CLI's last list without one are skipped.
  For a saved server that is not live, `ServerBrowser.KindOf` reads the kind from the id.
- `ServerPlayer.State` (`Playing`, `Joining`, `Reserved`, `Queued`, `Spectating`, `Commander`, `TeamUnknown`) is set
  by each source: bflist, keeper and BF3's server query from team and type, Blaze from its player state, Battlelog's
  roster as `TeamUnknown`. The app, the CLI and the site API (`role`) show the state instead of guessing from team 0.
- `PlayerIndex` matches players across sources by persona id first; by name only when one side has no persona id.

## Consequences
- A bflist server without a GUID shows up, can be favorited and has its own details, but can't be joined and has no
  Battlelog page.
- A favorite of a BFV server is its game id, which may change when EA restarts the server.
- Friends on a server are still matched by name: Snow's and Battlelog's presence give names, not persona ids.

## Where
- `src/Snow.App/ServerModels.cs` (`GameServer`, `ServerIdKind`, `ServerPlayer`, `PlayerState`, `PlayerIndex`)
- `src/Snow.App/ServerBookmarks.cs`, `src/Snow.Gui/ViewModels/ServersViewModel.cs`, `src/Snow.Gui/ViewModels/ServersViewModel.Join.cs`, `src/Snow.Cli/Commands/ServerCommands.cs`
