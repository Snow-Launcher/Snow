# Games are launched directly with the EA app's environment variables, without the EA app

Status: Accepted

## Context
The EA app's helper starts a game with a set of `EA*` environment variables, which the game reads at launch; without
them a game hands off to the EA app. BF3 ignores the variables it predates and gets its auth from the command line
(`-AuthCode`, `-requestState`). `EARtPLaunchCode` is a date-derived handshake the game checks, ported from the EA
desktop client: `t = (104729*year) ^ (month*224737) ^ (day*350377)` over the UTC date, then `t ^ (t<<16) ^ (t>>16)`.
`EALicenseToken` is the owned offer, set by the EA app next to the opaque `EALaunchUserAuthToken`;
together they let the game's activation renew its license (BF3 reads its on-disk `.dlf` instead). Titles that drive
activation over LSX (e.g. BFH) connect to `EALsxPort`. A Steam copy's exe is DRM-wrapped and refuses to run ("Please
launch from your distribution platform") unless Steam provides its app context; with Steam running and `SteamAppId`
set, `steam_api` initializes as if Steam started it. The EA app's Steam/Epic bridges are `EASteamProxyIpcPort` and
`EAEgsProxyIpcPort`. The LSX entitlements a game reads decide ownership and online access (`ONLINE_ACCESS`).

## Decision
- Spawn the exe (through the Wine runner on Linux) with: `EAAuthCode=NeedsAFreshAuthCode`, `EALaunchEAID`,
  `EAGameLocale`, `EALaunchUserAuthToken` (the opaque OOA token, minted at launch when missing), `EAGenericAuthToken`
  and `EAAccessTokenJWS` (the access token), `EARtPLaunchCode`, `ContentId`, `EAConnectionId` (offer, else content
  id), `EALicenseToken` (offer), `EAExternalSource`/`EAEntitlementSource`/`EALaunchOwner` (`EA` or `STEAM`),
  `OPENSSL_ia32cap=~0x200000200000000`, and `EALsxPort` only when an LSX server is hosted (never a dead port).
- Steam copies: `SteamAppId`/`SteamGameId` and both proxy ports set to `0`, so the game talks to Steam directly, as
  the EA app does; an empty or whitespace app id means "not Steam", so the two stay consistent.
- LSX entitlements are the signed-in user's real ones from EA's `sdkEntitlements` query, never a canned set.
- A launch profile's arguments go after the launch's own, and its environment variables are applied last so they can
  override.
- The games are single-instance: switching servers ends the running copy and relaunches into the new reservation,
  like the EA app. A launcher that hands off to the real game (Sims 4: `TS4_Launcher_x64` to `TS4_x64`) counts as
  running while any process image lives under the install folder.
- For instrumentation on Windows, `SuspendedLauncher` creates the process with `CREATE_SUSPENDED` through
  `CreateProcess` (which `ProcessStartInfo` cannot do), with the same environment.
- Where the EA app is used instead (`EaLocalClient`), its local service at `127.0.0.1:3215` only answers requests with
  an allowed `Origin` header (`https://battlelog.battlefield.com`), and the launch's status link must be polled: that
  is what consumes the request; skipping it leaves it "active" and the next launch returns 409. A successful launch
  whose answer isn't JSON or has no status link counts as launched with nothing to poll. A cancelled call stays a
  cancellation and is not reported as "EA app not running".

## Consequences
- Each title's needs are covered by one variable set; new titles may need more variables.

## Where
- `src/Snow.Core/Battlelog/GameLauncher.cs` (`GameLauncher.BuildEnvironment`, `Launch`, `IsAnyRunningUnder`)
- `src/Snow.Core/Battlelog/RtpHandshake.cs` (`RtpHandshake.Create`)
- `src/Snow.Core/Battlelog/SuspendedLauncher.cs` (`SuspendedLauncher`)
- `src/Snow.Core/Battlelog/EaLocalClient.cs` (`EaLocalClient`)
- `src/Snow.Core/Ea/EaEntitlement.cs` (`EaEntitlement`)
