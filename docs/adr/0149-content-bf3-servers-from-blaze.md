# Battlefield 3 servers also come from BF3's Blaze server, over SSLv3

Status: Accepted

## Context
Snow's BF3 list came from bflist.io and Battlelog's server page. bflist.io queries the game servers it knows and shows
no passworded ones; Battlelog's page applies the account's saved Battlelog filter (one map for the test account) and its
paged search fails. Private servers, which BF3 marks with a non-empty `secret` attribute, were missing. The player
counts of Battlelog's list include reserved slots and players stuck joining, which server admins use to make empty
servers look busy ("seeding").

BF3's own server browser asks EA's Blaze server for `battlefield-3-pc`. Its address comes from the redirector
`gosredirector.ea.com:42127` (TLS 1.2). The Blaze server itself speaks only SSLv3 with RC4-MD5, which .NET, SChannel
and OpenSSL refuse. Both certificates are MD5-signed by EA's "OTG3 Certificate Authority", whose 1024-bit key
(exponent 3) is in bf3.exe's DirtySDK certificate table.

## Decision
- `BlazeServerList.Bf3` asks the redirector for the server, opens an `Ssl3Connection` (Snow's own SSLv3 RC4-MD5 client: key
  derivation, record MACs and both Finished messages are checked), and speaks Fire1 framing (12-byte header) with Heat2.
- Certificates are trusted only if they are valid now, match the host name and carry an OTG3 signature checked with
  the OTG3 key Snow carries (`BlazeAuthority.Otg3`). No system trust store is involved, so it works the same on Windows and Linux.
- Sign-in is `silentLogin` (1/0x32) with Battlelog's `encryptedToken` from `/bf3/launcher/token/1/{personaId}` and the
  persona id, as BF3 does when Battlelog starts it. A refused sign-in is not retried for 10 minutes.
- The list is `getGameListSnapshot` (4/100, browser list `RSPGameBrowser`, game version `69`) followed by
  `getFullGameData` (4/103) for all listed games, 50 per call. The answer is kept for 20 seconds, so a server's
  details reuse it. Each refresh signs in on a new connection and closes it.
- Snow no longer reads Battlelog's server list for BF3. Every BF3 server is in Blaze, so the list is bflist.io plus
  Blaze, and the filter saved on battlelog.com (which only limits Battlelog's list) no longer hides servers. Snow never
  reads, changes or resets that filter. A server's Battlelog page, players and rules are not filtered and are still
  read by GUID for its details.
- A Blaze game's `PGID` is its Battlelog GUID; Blaze servers merge with bflist.io by it.
  - bflist.io's player count is kept (it comes from the game server itself). A server only in Blaze counts the
    players Blaze shows as connected; joining, reserved and queued players are not counted.
  - Servers only in Blaze are added without an address. Snow offers to join them through Battlelog by their GUID,
    like any other BF3 server; a join to one has not been tried yet.
  - `GameServer.Reserved` holds the reserved slots; the app shows them as a tag, the CLI on the details line.
- In a server's details, Blaze's players add their state: players Battlelog lists without teams get Blaze's state,
  and joining, reserved and queued players missing from the list are added. Blaze has no teams for BF3 (`TIDX` is
  always 65535) and no addresses, so teams still come from bflist.io or BF3's server query.

## Consequences
- SSLv3 and RC4 are broken ciphers. What crosses them is the BF3 sign-in token and public server data, the same as
  BF3 itself sends. Snow never uses this client for anything else.
- If EA renews the certificates with another authority, or BF3's game version changes, the BF3 Blaze list stops
  and Snow falls back to bflist.io alone with a note in the list's problems.
- Private servers show no ping, because Blaze gives no address.
- The BF3 list no longer carries Battlelog's list fields (tick rate, FairFight); a server's details
  still show them from its Battlelog page.

BF4 and Hardline use the same list client; see ADR 0150.

## Where
- `src/Snow.Content/Servers/Ssl3Connection.cs` (`Ssl3Connection`, `Rc4`)
- `src/Snow.Content/Servers/BlazeAuthority.cs` (`BlazeAuthority.Otg3`)
- `src/Snow.Content/Servers/BlazeServerList.cs` (`BlazeServerList`); `BlazeChannel.cs` (`Fire1Connection`)
- `src/Snow.Core/Battlelog/BattlelogSession.cs` (`LoginTokenAsync`)
- `src/Snow.App/ServerBrowser.cs` (`Merge`), `src/Snow.App/ServerModels.cs` (`GameServer.WithBlaze`), `src/Snow.App/ServerBrowser.Gateway.cs` (`WithBlazeStates`)
