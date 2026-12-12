# Battlelog opens in a Snow-owned browser profile that reports Windows

Status: Accepted

## Context
Battlelog refuses browsers that do not pass its "Windows Vista or later" check. On Linux the user's everyday browser
should stay untouched. Firefox can override `navigator.platform`, `oscpu` and `appVersion` through prefs; Chromium can
only change its user agent. Snap Firefox cannot read hidden folders in `$HOME` (such as `~/.local`). Battlelog keeps a
browser signed in for about a week after a visit, and after a sign-in always lands on the game's home page, whatever
page was asked for.

## Decision
- Windows: the default browser.
- Linux: a Snow-owned Firefox profile (`<LocalAppData>/Snow/battlelog-browser`, or
  `~/snap/firefox/common/snow-battlelog` for Snap Firefox) whose `user.js` is rewritten on every open with
  `general.useragent.override`, `general.platform.override=Win32`, `general.oscpu.override`,
  `general.appversion.override` and no first-run/default-browser prompts. It is started without `--no-remote`, so an
  open profile gets a new tab. Without Firefox, a Chromium-family browser with its own `--user-data-dir` and a Windows
  `--user-agent`: the known ones on `PATH`, else the default browser (`xdg-settings`) when its desktop entry starts a
  Chromium-family program, which covers AppImages. Flatpak browsers aren't used: they can't reach the data folder.
- The browser is started through `setsid -f` with output to `/dev/null`, so it outlives Snow and the terminal and does
  not print into it.
- Every Battlelog page Snow opens goes through a fresh one-time SSO sign-in address for the active account:
  `/{game}/sso/?tokentype=code&returnUrl=<page path>&code=…` signs in and lands on the page in one tab (checked
  2026-12-05 with server lists and profile pages). This replaces a 6-day "signed in recently" marker, which opened
  signed out after a logout or with the wrong soldier after an account switch.

## Consequences
- In the Chromium fallback, `navigator.platform` still says Linux.

## Where
- `src/Snow.Core/Battlelog/BattlelogBrowser.cs` (`BattlelogBrowser`)
