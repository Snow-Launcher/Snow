# The EA client stand-in is started before an anti-cheat game

Status: Accepted

## Context
Since EA's update of December 2026 Battlefield V (1.0.78.49775) stopped 1-2 seconds after its start with "The title is
installed in a language that you are not entitled to play" and never connected to Snow's LSX. EA Emulater had the same
error in Battlefield V (its issue 151) and Kyber in Battlefront II. Language, entitlements and LSX answers play no part.

A Windows trace of the start showed the game reading `WOW6432Node\Origin\ClientPath` and starting that program, Snow's
`sdiagnhost.exe` (ADR 0098, 0099), twice. Both were ended within 0.2 seconds with 0xC0000906, then the dialog came. Who
ends them isn't known; Defender logged nothing. With a `sdiagnhost.exe` already running, the game did not stop: it
connected to LSX and reached the menu (2026-12-13).

## Decision
- On Windows, before it starts a game with EA's anti-cheat, Snow starts the stand-in itself, if `ClientPath` names it. With
  the real EA app registered nothing is started.
- It runs until the last such game has ended, and is only ended by the Snow that started it. If that Snow quits first, the
  stand-in stays until Windows signs out; it is idle.
- A stand-in that doesn't start is a warning, not a failed launch.
- Games without the anti-cheat are left as they were: they start the stand-in themselves. Battlefront II and Hardline were
  checked on 2026-12-13.
- Those games don't end it when they close. While Snow's app follows a game it notes each `sdiagnhost.exe` whose parent
  is that game, and ends exactly those afterwards. Windows uses the same program for its troubleshooters, so one with
  another parent is never touched.

## Where
- `src/Snow.Core/Platform/EaClientStandIn.cs`
- `src/Snow.Core/Battlelog/GameLauncher.cs` (`LaunchAsync`)
- `src/Snow.LocalServer/EaClientRedirect.cs` (`NoOpExe`)
- `src/Snow.Core/Platform/LeftStandIns.cs`, `src/Snow.App/Host/GameTracker.cs`
