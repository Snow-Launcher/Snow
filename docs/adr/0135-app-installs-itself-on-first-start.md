# The app installs itself on its first start

Status: Accepted

## Context
Only `snow install` (the command line) installed Snow: both programs into `%LocalAppData%\Programs\Snow`
(`~/.local/bin` on Linux), the `snow://` handler and the app menu entry (ADR 0076). The website tells Windows users to
download and start `snow-app-win-x64.exe`. Started that way, the app ran from the download folder: the website's Join
links did nothing, there was no Start menu entry, and game shortcuts asked for `snow install`.

## Decision
- On start, `AppInstall.Needed` checks whether the running app should install itself: not a package (`.deb`), not a
  development build (`snow-app.dll` next to the exe), and either nothing is installed yet or the installed app is
  older than this one (its file version on Windows). The installed app itself only installs when the command line is
  missing. A newer installation is never overwritten.
- `AppInstall.InstallAsync` copies the running app into place (as self-update does), downloads the command line of the
  same version from that release, checked against `SHA256SUMS` (`SelfUpdate.InstallCliAsync`), points `snow://` at
  it and creates the app menu entry. Without a release or a network the app still works; it says so.
- The EA stub and `link2ea` stay with the app's existing question (ADR 0064).
- On Windows it also adds `%LocalAppData%\Programs\Snow` to the user PATH once the command line is there
  (`UserPath`, shared with `snow install`). Until 9 Dec 2026 that stayed with `snow install`, so most Windows users,
  who only downloaded the app, couldn't type `snow` in a terminal. So that those installations get it too, every
  start of an installed app adds it when it's missing. A failure only warns. `snow uninstall` removes it as before.

## Consequences
Downloading the app is enough on Windows and Linux; the command line is optional. On Windows a second download of a
newer app updates the installation and an older one leaves it alone. On Linux there is no file version to compare, so a
download only installs when nothing is installed yet; an existing installation updates itself through self-update.

## References
- `src/Snow.App/AppInstall.cs` (`EnsureOnPath`), `SelfUpdate.InstallCliAsync`
- `src/Snow.App/UserPath.cs`
- `src/Snow.Gui/App.axaml.cs` (`StartAsync`)
