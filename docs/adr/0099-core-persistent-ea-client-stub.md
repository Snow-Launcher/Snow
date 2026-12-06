# 0099 — The EA client stub is persistent, applied at install

## Status

Accepted.

## Context

Snow stands in for the EA app over LSX. For games to use Snow's LSX instead of
starting the real EA app, the Origin/EA Desktop `ClientPath` registry values
(HKLM) are redirected to a no-op windowless exe — the "EA client stub"
(`EaClientRedirect`, see ADR 0098 for the no-op choice).

Until now the stub was applied by `snow serve` / the app host at startup and
**restored on process exit**. That had two consequences:

- After Snow closed, `ClientPath` pointed back at `EADesktop.exe`, so launching a
  game (including via a `snow://` link that started the game while a host was
  running but had already torn the stub down, or any launch without an active
  stubbed host) opened the EA app.
- It coupled "the EA app is disabled" to "a Snow process is alive", which is not
  what a user who has replaced the EA app with Snow wants.

Now that Snow launches EAAC (Javelin) games itself (ADR 0098), there is no
remaining launch path that needs the real EA app.

## Decision

The stub is **persistent**: applied once and left in place until it is explicitly
removed.

- `snow install` applies it (Windows), elevating once via UAC. `snow stub-ea
  on` / `off` apply or restore it on demand; both self-elevate when not already
  administrator.
- `snow uninstall` restores the original `ClientPath` values (it already did,
  via `EaClientRedirect.HasLeftover`).
- The app host / `snow serve` no longer restore a stub they did not create: on
  Windows, if a stub is already present (`HasLeftover`), the host treats it as
  the persistent one and leaves it untouched on exit. A host that applies the
  stub itself (none was present) still restores it on exit, as before.
- Under Wine the stub stays per-session (per prefix), restored when the session
  ends; the persistent model is Windows-only.
- The app asks before starting a game when the persistent stub is missing on
  Windows (`EaStubQuestion`, from Play, the campaign, server joins and `snow://`
  links): Fix it (one UAC prompt), Start anyway, or Cancel. It brings its window up
  for that, since a launch link starts Snow in the tray, where the startup offer
  never showed and the game quietly opened the EA app (Windows checks, 2026-12-02).
  It doesn't ask for BF3 and VU, which don't use the EA app, when Snow already runs
  as administrator, or after "Don't ask again" on the startup offer.

## Consequences

- While Snow is installed, the EA app no longer launches games; Snow handles
  every launch. Restore it with `snow stub-ea off` or `snow uninstall`.
- `snow://` links and cold game launches no longer open the EA app.
- One UAC prompt at install time (HKLM write), instead of none and a broken
  launch experience.
