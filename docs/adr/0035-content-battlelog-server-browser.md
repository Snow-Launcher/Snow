# Battlelog's server browser is read only with unfiltered requests, and its shuffled pages are merged by GUID

Status: Superseded by 0149 and 0150 (Snow no longer reads Battlelog's server list for any game)

## Context
Battlelog's own server browser for BF3, BF4 and Hardline lists servers that bflist.io misses, especially
password-protected and small community servers. Facts about it:
- A request with Battlelog's filters (`filtered=1`) is saved as the account's browser filter on the website. Snow
  must not change what the user sees on battlelog.battlefield.com.
- BF4 and Hardline page through `/{game}/servers/getServers/pc/?offset=..&count=60`, 60 servers a page, in an order
  shuffled per request, so pages overlap.
- BF3's browser (`/bf3/servers/pc/`) only hands out a sample with its page.
- The answer is `getServers`' `data`, or a browser page's `context.servers` / `globalContext.servers`; a server's
  `show` page carries one as `context.server`.
- Slot types: 1 queue, 2 soldiers, 4 commanders, 8 spectators. Presets: 1 Normal, 2 Hardcore, 4 Infantry only,
  8 Custom, 16 Classic. Regions are bit codes (1 NAm, 2 SAm, 8 Afr, 16 EU, 32 Asia, 64 OC).
- A BF4 server's commander slots (type 4) come on top of its soldier slots (type 2): a 64-slot server with two
  commanders can hold 62 + 2 or 64 + 2, and a full commander seat says nothing about room for a soldier.
- Game modes are bits from one table shared by every game (`context.gameModes`). BF3's Scavenger is 4194304; BF4's
  Squad Obliteration is 137438953472. Hardline calls its Conquest
  "Turf War", Crosshair "Hit" and Rescue "Hostage" in game.

## Decision
- `BattlelogServerList.ListAsync` only sends unfiltered requests and leaves filtering to the caller.
- For BF4 and Hardline it fetches pages four at a time (at most 10 pages), merges them by server GUID, and stops at a
  short page or a round that brought nothing new. A page that is not a server list (an error page, a redirect, not
  JSON) is asked for once more; if it fails again it is skipped and the fetch goes on, so only a real short page ends
  the list. For BF3 it takes the browser page's sample.
- `TryParse` accepts any of the answer shapes and returns null for anything else (an error, a redirect), so an empty
  list means "no servers" and never "failed"; `Parse` turns null into an empty list for single pages.
- A server's players and max players are its soldier slots only, so a count never mixes in a seat its maximum leaves
  out; commanders are kept in `Commanders` and shown as their own tag. Free slots and "full" are about soldier slots,
  which is what a join as a soldier needs.
- `ModeLabels` maps the shared mode bits to names for BF3 and Hardline; BF4 codes go through `Bf4ModeName`, which uses
  bflist's names because the list shows them that way. Codes for other games are learned from servers both lists carry.

## Consequences
- The user's saved Battlelog filter is never overwritten by Snow.
- One bad page in a batch costs at most that page's 60 servers instead of every page after it. A skipped page is not
  reported as a problem.
- Servers bflist.io also lists take their counts from bflist (`numPlayers`/`maxPlayers`, see the merge ADR). Whether
  bflist counts BF4 commanders in `numPlayers` is not checked; if it does, those rows can still read 64/64 with 62
  soldiers.
- The Battlelog list is a best effort union; it is merged with bflist.io (see the bflist ADR) for completeness.

## Where
- `src/Snow.Content/Servers/BattlelogServerList.cs` (`ListAsync`, `ReadPagesAsync`, `Parse`, `TryParse`, `ParseServer`, `ModeLabels`, `RegionName`)
- `src/Snow.Cli/Commands/ServerCommands.cs` (`ServersCommandAsync`)
