# Battlefield 1 players come from BF1's Blaze server

Status: Accepted

## Context
EA's Battlefield service (ADR 0145) has no call for a server's players: `getFullServerDetails` only adds the owner's
admin, VIP and ban lists, and 14 likely method names answered "Method not found". The players live in Blaze, EA's game
server system: gametools.network's fields (`player_id`, `slot`, `join_time`, `que`, `loading`) are Blaze's.

Checked live on 2026-12-19 with the active account, outside the game:
- The Blaze client id is `GOS-BlazeServer-BFTUN-PC` (BF4's is `GOS-BlazeServer-BF4-PC`, Hardline's
  `GOS-BlazeServer-HAVANA-PC`). Open BF1 admin tools use the same id and calls.
- EA's redirector (`https://gosca.ea.com:44125/redirector/getServerInstance`, XML) names the server for the service
  `battlefield-1-pc`: `diceprodblapp-09.ea.com:10553`. Its certificate is signed by "GOS 2011 Certificate Authority",
  which it doesn't send; the leaf is valid until 2032.
- The Blaze server speaks TLS 1.2 with a certificate from "GOS 2015 Certificate Authority" (valid until 2030), and
  wants `TLS_RSA_WITH_AES_256_GCM_SHA384`, which .NET on Linux doesn't offer by default.
- Frames have a 16-byte header (payload size, metadata size, component, command, message number, message type in the
  top three bits of byte 13); fields are TDF ("Heat2"): a 3-byte tag of four 6-bit characters, a type byte, a value.
- `Authentication.login` (component 1, command 10) takes `AUTH` (the auth code), `EXTB`, `EXTI`.
  `GameManager.getFullGameData` (4, 103) with `GIDL` = [gameId] returns `LGAM[]` with `GAME` (attributes, map, mode,
  description, settings, admins, VIPs) and `PROS[]`, one per player: `NAME`, `PID`, `TIDX` (team 0/1), `STAT`
  (`PlayerState`: 1 queued, 2 connecting, 4 connected, …), `PATT` { latency, rank, premium }. A 64/64 server listed 64
  players. Queued players aren't in `PROS`; only the queue count is known.
- Three sign-ins within a few seconds got the third connection cut at the handshake; a few minutes later it worked
  again. One connection served five servers in a row with one sign-in.
- An account without Battlefield 1 (account 2) gets the list and details from EA's Battlefield service, but Blaze
  refuses its sign-in with `AUTH_ERR_NO_SUCH_ENTITLEMENT` (error `0x003f0001`).

## Decision
- Blaze needs an account that owns Battlefield 1, not the active one. The server browser tries, in this order, the
  account it's already connected with, the active account, then the other saved accounts with a usable sign-in. An
  account refused with `AUTH_ERR_NO_SUCH_ENTITLEMENT` isn't tried again in that session.
- There is no second source. gametools.network was the fallback at first, but on 2026-12-19 it timed out (15 s) while
  Blaze answered, and it delayed the details for nothing. When Blaze fails, the details show the description, rotation
  and rules with a note in place of the players (no account owns BF1, or the reason EA's server gave); BF1 details are
  kept for 30 s and not at all without players, so opening the server again retries.
- `BlazeRoster` (per game since ADR 0147's BFV update) keeps one signed-in connection and reuses it. After 45 s idle it pings first and signs in again
  if the ping fails; after 5 min idle it closes. When a connection or sign-in is refused it waits 2 min before trying
  again. After `AUTH_ERR_NO_SUCH_ENTITLEMENT` it doesn't try
  again for that account.
- The Blaze certificate must chain to the GOS 2015 authority, built into Snow, and match the host name. The redirector
  is accepted only with its known certificate (SHA-256 thumbprint), and only a host under `ea.com` is taken from it. The
  auth code goes only to the checked Blaze server.
- On Linux the client offers the ECDHE and RSA AES-GCM suites explicitly; Windows uses its own defaults, which include
  them.
- Snow reads only (`login`, `getFullGameData`, `ping`); it never joins or changes a game through Blaze.
- Players map to the server browser as: connected players on team `TIDX + 1`, everyone else "joining"; rank and ping from
  `PATT`, ping kept only between 1 and 9998 ms.

## Consequences
- Opening a BF1 server signs a BF1-owning saved account in to BF1's Blaze as an unofficial client, as the BF1 admin
  tools do; that can be an account other than the active one. Snow keeps that to one connection.
- Queued players' names and platoon tags aren't shown (gametools.network had both).
- If EA changes the redirector certificate, BF1 shows no players until Snow is updated; the
  GOS 2015 authority expires in 2030.
- On Windows the redirector needs TLS 1.1 (ADR 0151).
- One account has one Blaze session per game: when BF1 signed in with the account Snow was using (2026-12-21), Snow's
  connection kept answering pings but refused the players request with `0x40040000`, likely "authentication required".
  `BlazeRoster` then drops the connection (`BlazeRoster.SignedOut`), and the next saved account is tried. While the
  game (`bf1.exe`, `bfv.exe`) runs, Snow signs in with no account at all: the game may run with an account other than
  the one active in Snow, and signing that one in again could sign the game out. The server shows that its players
  come back once the game is closed. BF3, BF4 and Hardline follow the same rule (ADR 0150).

## Where
- `src/Snow.Content/Servers/BlazeRoster.cs` (`BlazeRoster`, `BlazeRosterGame`), `src/Snow.Content/Servers/BlazeChannel.cs` (`Fire2Connection`), `src/Snow.Content/Servers/Heat2.cs`
- `src/Snow.Content/Servers/BlazeRedirector.cs` (`LookUpAsync`, the XML redirector), `BlazeModels.cs` (`BlazePlayer`, `BlazeException`)
- `src/Snow.App/ServerBrowser.Gateway.cs` (`RosterPlayersAsync`, `BlazePlayersAsync`, `BlazeCandidates`, `FromBlaze`), `ServerBrowser.cs` (`Dispose`),
  `src/Snow.App/SnowSession.cs` (`GetAuthCodeForAsync`)
