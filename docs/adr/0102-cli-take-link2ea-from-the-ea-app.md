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

Since 2026-12-13 only for games with EA's anti-cheat; other games start from a helper that does this (ADR 0141).

## Amendment: Steam's Stop closes the game

Steam's Stop ends only what it tracks: the link handler. While the game runs,
the handler holds a `follow` command open with the running Snow; when the
handler dies before the game does, Snow posts WM_CLOSE to the game's windows
(the anti-cheat forbids terminating it), unless Snow itself is shutting down.

## Amendment: Snow's app isn't started inside Steam's game

When Snow isn't running, the link handler starts the app. As the handler's child, the app belonged to what Steam tracks as
the game: Steam's Stop closed Snow too, and after quitting in the game Snow stayed in the tray as a part of it
(reported by a player with BF4, 2026-12-13; with Snow already running, neither happened). So on Windows the app is
started with the desktop's process as its parent and without Steam's variables, which would also have reached every
game started from that app later. If that fails, it starts as before.

## Amendment: the handler has no window and leaves with the game

The handler is the console program, so Windows gives it a window. Hiding that only works in the old console: in Windows
Terminal, the default on Windows 11, it is merely minimised (checked 2026-12-13). So the handler also lets go of its
console, which closes the window; nobody could read what it prints there anyway.

It also waited 60 seconds before it first looked whether the game still ran, so after a short game it stayed for the rest of
that minute (a player saw about 20 seconds with BF4, 2026-12-13). Now it looks from the start and leaves a few
seconds after the game. The minute is kept for a game that hasn't appeared yet, and for games with EA's anti-cheat, whose
launcher may be gone before the game is there.

## Amendment: a link nothing can open is taken without asking

Steam copies are handed to Steam by default (ADR 0100), and Steam opens
`steam2ea://`. On a PC without the EA app, where the user never accepted
"Fix it", nothing handled that link: Windows showed "no application is
associated" and the game never started. So before handing a game to Steam,
Snow registers the installed `snow.exe` for each of the two links that no
program can open: no handler in `HKEY_CLASSES_ROOT`, or one whose program is
gone. A working handler, the EA app's included, is never replaced, so the
"never half Snow's" rule above is kept: there is no EA app half. It needs no
admin rights, and `snow stub-ea off` and `snow uninstall` remove it like any
other Snow handler.

## Amendment: Steam's Play opens Battlelog for BF3 and Hardline

Both games only bounce to Battlelog when started bare (ADR 0124). BF3's exe has the address `/bf3/sso/` built in, and
a player's Steam start opened it with a 212-character token (2026-12-12). Battlelog refused that with "Wrong email or password"
(`/gate/?reason=pass`), while Snow's own `?tokentype=code&code=` address signed in. So for these games the link handler
opens Battlelog signed in, as `snow launch` does, and doesn't start the exe. Snow doesn't hand them to Steam either
(`snow launch bf3 --raw`), since Steam would only send the link back.

## Where

- `src/Snow.Core/Battlelog/Link2EaScheme.cs` (`IsTaken`, `IsTakenBy`, `ClaimUnhandled`, `Release`)
- `src/Snow.App/Launch/DirectLauncher.cs` (`ClaimSteamLinks`)
- `src/Snow.Cli/Commands/SnowSetupCommands.cs` (`StubEa`, `HandlerExe`)
- `src/Snow.App/SystemFixes.cs` (`Link2EaMissing`)
- `src/Snow.Core/Platform/IndependentProcess.cs`
- `src/Snow.Cli/ConsoleWindow.cs`, `src/Snow.Cli/Commands/LaunchCommands.cs` (`GameEnded`)
