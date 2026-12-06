# 0102 — Snow takes the link2ea:// and steam2ea:// handlers

## Status

Accepted.

## Context

Steam doesn't start an EA game's executable itself. Its Play button opens
`steam2ea://launchgame/<steam app id>?platform=steam&theme=...` (seen as BFV's
`%command%`), which Windows hands to the EA app's `EASteamLauncher.exe`; some
games use `link2ea://launchgame/...`, handled by the EA app's `Link2EA.exe`. So with the EA client stub applied (ADR 0099), a
Steam copy started from Steam, or from Snow's "launch through Steam" (ADR 0100),
still brought up the EA app, which then failed to bind LSX port 3216 because
Snow already holds it (EA app error EC:10701).

## Decision

`snow stub-ea on`, and the app's "Fix it" for a missing stub, register Snow as
the handler for both under `HKCU\Software\Classes\link2ea` and `...\steam2ea`. A per-user class
overrides the EA app's machine-wide one, needs no admin rights, and is removed
by `snow stub-ea off` and `snow uninstall`, which brings the EA app's handler
back.

The handler (`Snow.exe link2ea://...` or `steam2ea://...`) reads the Steam app id, finds the
installed game whose `steam_appid.txt` has it, and launches that game directly,
handing it to the running Snow when there is one, and stays until the game has
exited, like the EA app's launcher would. Such a launch is marked
`FromSteam`, and a `FromSteam` launch never routes through Steam again, which
would loop Snow → Steam → link2ea → Snow.

The handler is the CLI. Both `stub-ea on` and the app register the installed
`Snow.exe` once it exists (also during `snow install`, which copies it first);
only a Snow that was never installed registers the `Snow.exe` that ran it. A
downloaded copy is often deleted after installing, and a handler pointing at it
would leave Steam's Play doing nothing.

Snow tells two questions apart:

- Is a handler Snow's? Its command names Snow. `stub-ea off` and `snow uninstall`
  remove every such handler, also one whose program is gone.
- Does it work? The program its command starts exists (`snow doctor`), and, for
  the app's "Fix it", is the installed copy. A handler pointing at a deleted or
  other copy therefore shows the "Fix it" prompt again, which re-registers the
  installed copy after the user agrees.

`stub-ea off` gives the handlers back only after the EA client stub is restored.
When the administrator step is refused or fails, both stay as they were, so the
system is never half Snow's and half the EA app's.

## Consequences

- Steam launches of EA games no longer start the EA app while the stub is on.
- Only `launchgame` links are handled; other link2ea actions report that Snow
  can't start the link.

## Amendment: Steam sees the game for the whole session

Steam can't see an anti-cheat-protected game such as `bfv.exe`; it tracks
`EAAntiCheat.GameServiceLauncher.exe`, which exits about 90 seconds after the
start, and Steam then drops the game as ended. The EA app's `EASteamLauncher.exe`
avoids this through Steam's API. Snow's link handler does the same with the
`steamclient64.dll` in the user's Steam folder (nothing of Valve's is shipped):
it connects as the Steam app id and stays connected until the game exits. This
uses Steam's unpublished client interface (`SteamClient021`, falling back to
older versions); if Steam changes it, the only loss is the "playing" status.

## Amendment: Steam's Stop closes the game

Steam's Stop ends only what it tracks: the link handler. While the game runs,
the handler holds a `follow` command open with the running Snow; when the
handler dies before the game does, Snow posts WM_CLOSE to the game's windows
(the anti-cheat forbids terminating it), unless Snow itself is shutting down.

## Where

- `src/Snow.Core/Battlelog/Link2EaScheme.cs` (`IsTaken`, `IsTakenBy`, `Release`)
- `src/Snow.Cli/Commands/SnowSetupCommands.cs` (`StubEa`, `HandlerExe`)
- `src/Snow.App/SystemFixes.cs` (`Link2EaMissing`)
