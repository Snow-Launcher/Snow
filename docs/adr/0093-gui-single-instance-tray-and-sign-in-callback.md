# One app per user, living in the tray, also receives EA's sign-in callback

Status: Accepted

## Context
Snow keeps running work in the background (Battlelog's buttons, your presence, friends), so closing the window must
not end it. A second click on the launcher should bring up the running app instead of starting another. EA's
sign-in ends on a `qrc://` link, which the operating system hands to the registered program as a new process.
The Windows tray shrinks a large icon with a filter that breaks the snowflake's thin lines into an X.

## Decision
- `Program.Main` first checks for a `qrc://` callback (`QrcScheme.IsCallback`) and forwards it to the loopback
  listener of the sign-in that is waiting (in the running app or in the CLI) via `QrcScheme.ForwardToLoopbackAsync`
  and `OAuthOptions.LocalCallback`; that process then exits.
- `SingleInstance` claims a per-user named pipe `snow-app-{UserName}` (`PipeOptions.CurrentUserOnly`). A later start
  connects (300 ms timeout), writes `show` (or `tray` for the login start, which does not open the window) and exits.
- `--tray` (the login start) starts in the tray without a window. Closing the window hides it; only "Quit Snow" in
  the tray menu ends the app (`ShutdownMode.OnExplicitShutdown`).
- A shutdown, restart or logout must close Snow: Avalonia asks every opened window to close (`OSShutdown`, or
  `ApplicationShutdown` for a Windows logoff), and a cancelled close tells the system that Snow refuses. Until 13 Dec
  2026 Snow hid its window then too, which stopped the shutdown on CachyOS until Snow was quit. Only a close by the user
  (`WindowClosing`) hides it now. The host is stopped after the main loop ends, for at most 3 seconds.
- The tray icon is the frame of `logo.ico` closest to the tray's size, handed over as is: on Windows the width from
  `GetSystemMetrics(SM_CXSMICON = 49)` (at least 16 px, larger when scaled), elsewhere 32 px. The frame is found by
  reading the ICO directory: a 6-byte header (image count at offset 4), then 16 bytes per image with width at 0,
  height at 1, data size at 8 and data offset at 12; a width of 0 means 256.
- The exe embeds a multi-size icon (every size Windows asks for, scaled once from the logo) and the window icon is the
  `.ico`, so Windows picks the size it draws for the title bar, taskbar and Alt+Tab.

## Consequences
- A second start, or a login start while the app runs, costs one pipe round trip.
- The tray icon depends on `logo.ico` carrying small frames.

## Where
- `src/Snow.Gui/Program.cs` (`Program.Main`)
- `src/Snow.Gui/Services/SingleInstance.cs` (`SingleInstance.Claim`, `ListenAsync`)
- `src/Snow.Gui/App.axaml.cs` (`App.OnFrameworkInitializationCompleted`, `CreateTrayIcon`, `TrayIconImage`)
- `src/Snow.Gui/Snow.Gui.csproj` (icon items)
