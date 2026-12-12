# Desktop helpers pass user text to scripts through environment variables, never as script

Status: Accepted

## Context
On Windows, notifications (toasts), the save-conflict dialog and Start-menu shortcuts are made through PowerShell (WinRT
access, Windows Forms) and Windows Script Host, which needs no extra package. Texts such as game and friend names come
from outside and could contain script syntax. On Linux, notifications go through the desktop's notification service and
dialogs through zenity or kdialog. On Windows, Battlelog checks the browser it is opened in; the sign-in link Snow uses
is one-time and short-lived.

## Decision
- Every text and path goes into these scripts as an environment variable (escaped as XML for toasts) and is read there;
  nothing is spliced into the script source.
- Linux notifications use `notify-send`, else D-Bus directly; Snow's logo is written once next to Snow's files for them.
  Each kind ("updates", "downloads", "friends", "messages", "kicks") can be turned off, and the app lists every notification whether or not
  the desktop shows it.
- Battlelog is opened with a one-time sign-in link in a browser that reports Windows.
- Autostart is an XDG entry (`~/.config/autostart/snow.desktop`) on Linux and the per-user Run key on Windows, starting
  the app with `--tray`.
  It is on by default (`startAtLogin`): on its first start after a new install the app creates the entry once
  (`Autostart.ApplyDefault`, remembered as `startAtLoginApplied`), so turning it off later, in Snow or in the desktop's
  startup settings, sticks. Existing settings files keep the value they have.

## Consequences
Names with quotes or script syntax cannot inject commands.

## Where
- `src/Snow.App/Notifications.cs`, `src/Snow.App/SaveConflictDialog.cs`, `src/Snow.App/MenuEntry.cs`
- `src/Snow.App/BattlelogOpener.cs`, `src/Snow.App/Autostart.cs`
