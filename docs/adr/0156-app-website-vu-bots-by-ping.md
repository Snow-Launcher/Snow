# Bots are told apart by their ping, on Venice Unleashed only

Status: Accepted

## Context
Venice Unleashed servers often run bots (fun-bots), and bflist.io counts them as players. It has no bot field. Checked
on 2026-12-27: 181 of 201 VU players had ping 65535, on servers that run bots and mostly with bot names; the others had
a real ping or 0. BF4 had 41 such players of 2376 and Hardline one of 55, spread over normal servers with ranks and
often without a team: people whose ping isn't measured yet. BF3 had none.

## Decision
- A VU player on a team with ping 65535 is a bot. In every other game nobody is. Names aren't looked at, since many bots
  carry ordinary ones. Ping 0 is a person.
- "Don't count bots" is a filter in the app and on the website, shown for VU only and on by default, since a bot server at the
  top of the list looks like a full one. It counts only people in the list, the sort order, "Hide empty" and the
  minimum of players, and leaves bots out of the app's player search. A server where only bots play counts as empty.
- The scoreboard always lists the bots, below the people, with "Bot" in place of the ping.
- The choice is stored as `CountBots`, so filters saved before get the default.
- Free slots and "full" still count bots, because a bot takes a slot.
- A server's row and details name the number of bots whether or not they are hidden.
- Snow's site API sends `bots` per server and `bot` per player. The website hides the switch when an older Snow doesn't.

## Consequences
- Someone who has just joined a VU server may count as a bot until the server has measured their ping.

## Where
- `src/Snow.App/ServerModels.cs` (`GameServer.IsBot`, `WithoutBots`, `ServerPlayer.FromBflist`)
- `src/Snow.App/ServerListFilter.cs` (`CountBots`), `src/Snow.App/SiteApi.cs`
- `website/js/sources.js` (`isBot`), `website/js/servers.js` (`counted`)
