# Snow serves LSX in place of the EA app and stubs the EA client path while games run

Status: Accepted

## Context
EA games talk to the EA app over LSX, a local socket (port 3216). BF3 is login-token based: the reservation's command
line carries everything. BF4, BFH and BFV drive activation over LSX (the Origin SDK socket). Games such as BF4, BFH, BFV
and The Sims 4 try to start the EA app, or refuse to start without it; BF4/BFH started from Battlelog open but never go
online. Under Wine there is no real EA app to disturb. Games built for Origin (BF4) answer an LSX `QueryImage` by taking
only the file name and opening it in Origin's avatar cache, `%LOCALAPPDATA%\Origin\AvatarsCache`. Some accounts' unique
name is a 16-hex-digit placeholder.

## Decision
- LSX is started for every launch (one per process; the host shares its own, a standalone launch hosts one until its game
  exits). If the port is taken (the EA app or another Snow), titles that need LSX fail and the rest still run; for VU, a
  taken :3216 means another Snow or the EA app already answers it, so VU uses that.
- The EA client path is pointed at a no-op while Snow serves games: under Wine always, on Windows when asked (needs
  admin). It is restored on dispose and on any process exit, in the same prefix it was applied in. A game with its own
  Wine prefix gets the stub there the first time it starts, kept until the host stops.
- LSX identity: the EA user id (pd) and country come from SAL (`query { me { pd country } }`) and are kept on disk per
  account (`LocalAppData/Snow/identity-<account>.json`), so a game started offline still gets the right identity.
- Friends are answered with `DisplayName` = the readable name (BestName), not the unique name.
- `QueryImage "user:<pd>"`: the avatar is written into Origin's AvatarsCache (inside the Wine prefix on Linux) and that
  path is answered.
- A game's `SetPresence` goes into the user's EA status while it plays.
- The device signature (needed only for `GetAuthCode`) is computed lazily.
- `GetAuthToken` and `GetAuthCode` never throw: a failed token refresh is warned about and answered with an empty
  value. `GetAuthToken` takes the launch token, so with EA unreachable the game gets the last access token, as a launch
  does.
- EA servers' reachability is a quick request whose answer is kept for a minute; any answer counts as online.

## Consequences
Games run without the EA app. Snow and the EA app cannot run LSX at the same time.

## Where
- `src/Snow.App/LsxHost.cs` (`LsxHost`, `EaClientStub`)
- `src/Snow.App/LsxAccountFactory.cs` (`LsxAccountFactory`, `KnownIdentity`, `Connectivity`)
- `src/Snow.App/Host/LsxPresenceBridge.cs`, `src/Snow.App/Host/EaClientStubs.cs`
- `src/Snow.App/Launch/DirectLauncher.cs`, `src/Snow.App/Launch/BattlelogJoiner.cs`, `src/Snow.App/SnowHost.cs`
