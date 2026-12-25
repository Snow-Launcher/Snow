# Battlefield 4 and Hardline servers also come from their Blaze servers

Status: Accepted

## Context
Snow's BF4 and Hardline lists came from bflist.io and Battlelog's server list. Battlelog's list applies the
account's saved Battlelog filter, bflist.io shows no passworded servers, and Battlelog's counts include reserved slots
("seeding"). BF3 had the same problem and now reads BF3's Blaze server (ADR 0149).

BF4 (`battlefield-4-pc`) and Hardline (`battlefield-havana-pc`) have their own Blaze servers. Both speak TLS 1.2 with
certificates SHA-1-signed by EA's "GOS 2013 Certificate Authority"; its 2048-bit key (exponent 65537) is in bfh.exe's
DirtySDK certificate table. BF4 frames with Fire1 (12-byte header), Hardline with Fire2 (16-byte header, like BF1).
BF4's address comes from the Fire1 redirector BF3 uses; Hardline's from the XML redirector BF1 uses, which has no BF4
entry.

Their sign-in is not BF3's: `silentLogin` (1/0x32), `login` 1/0x28 and 1/0x0a do not exist there, and `originLogin`
(1/0x98) refuses both Battlelog's code and an EA auth code. In BF4's client code, an EA auth code (token type
AUTHCODE) goes to `login` (command 0x0a) on component 0x23 with the `AUTH` field. EA's live servers take that for both
games, with an auth code for client `GOS-BlazeServer-BF4-PC` or `GOS-BlazeServer-HAVANA-PC`, the ids the games ask the
EA app for.

## Decision
- `BlazeServerList` is one list client for BF3, BF4 and Hardline. Per game it knows the service name, the game
  version the browser list needs (`VSTR`: BF3 `69`, BF4 `4901`, Hardline `14211`), how to find and open the server,
  and how to sign in.
- BF4 and Hardline sign in with an EA auth code for the game's Blaze client id (`SnowSession.GetAuthCodeForAsync`),
  through `login` 0x23/0x0a. Battlelog is not needed. A refused sign-in is not retried for 10 minutes.
- Certificates are trusted only if they are valid now, match the host name and carry a GOS 2013 signature checked with
  the key Snow carries (`BlazeAuthority.Gos2013`). No system trust store is involved.
- The list is `getGameListSnapshot` (`RSPGameBrowser`) and `getFullGameData` 50 games per call (the servers refuse
  100), the same as BF3.
- Snow no longer reads Battlelog's server list for BF4 and Hardline. The lists are bflist.io plus Blaze, so the filter
  saved on battlelog.com no longer hides servers. Snow never reads, changes or resets that filter. Server details still
  read the Battlelog page, its players and keeper's live scoreboard by GUID.
- From Blaze come what Battlelog's list gave: tick rate, FairFight, PunkBuster, preset, ranked (server type RANKED or
  OFFICIAL; UNRANKED is unranked; PRIVATE is left unknown), spectator slots (`CAP[2] + CAP[3]`), queue slots, and
  commanders. `RNFO.CRIT` gives the role capacities: `soldier.RCAP` is the player limit and `commander.RCAP` the
  commander slots (`CAP[0]` counts both). Players with role `commander` count as commanders, not players.
- BF4 and Hardline games have one team id (65534) and give every player team index 0, so team indexes only count
  when a game lists at least two teams. Teams still come from keeper or bflist.io.
- bflist.io's player count is kept; servers only in Blaze count connected players, as for BF3.

- Snow never signs in to a game's Blaze server while that game runs on this PC (BF3, BF4 and Hardline). EA keeps one
  session per account: a second BF4 sign-in made the server close the first connection, and Hardline's server signed
  the first one out. The check runs before the lookup and again right before the sign-in. Meanwhile Snow keeps the last
  Blaze list, or shows bflist.io alone if it has none.

## Consequences
- A game running on another PC with the same account isn't seen, so an open Servers page here can still disconnect it.
- A BF4 or Hardline list without an EA sign-in falls back to bflist.io alone, with a note in the list's problems.
- If EA renews the certificates with another authority or the games' versions change, the Blaze part stops and the
  list falls back to bflist.io alone.
- Joining a server that is only in Blaze goes through Battlelog by its GUID; it has not been tried yet.
- Battlelog's server list is no longer read by any game; its code is gone and ADRs 0035 and 0067 are superseded.
  Only its mode names remain (`BattlelogModes`), for map rotations and battle reports.
- A server's queue comes from Blaze, which was Battlelog's list's job before. BF4's rosters list no queued players, so
  the queue is the snapshot's `QCNT` (the larger of that and the queued players in the roster, for BF3).

## Where
- `src/Snow.Content/Servers/BlazeServerList.cs` (`BlazeServerList`, `BlazeServer`)
- `src/Snow.Content/Servers/BlazeChannel.cs` (`TlsBlazeStream`, `Fire1Connection`, `Fire2Connection`)
- `src/Snow.Content/Servers/BlazeAuthority.cs` (`BlazeAuthority.Gos2013`)
- `src/Snow.Content/Servers/BlazeRedirector.cs` (`Fire1LookUpAsync` for BF4, `LookUpAsync` for Hardline)
- `src/Snow.App/ServerBrowser.cs` (`BlazeListAsync`), `src/Snow.App/ServerModels.cs` (`GameServer.WithBlaze`)
