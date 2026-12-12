# Snow updates itself from GitHub releases, checked by SHA-256 and swapped in by rename

Status: Accepted

## Context
Snow is distributed as single files on GitHub releases (`snow-linux-x64`, `snow-win-x64.exe`, a `.deb`, and a
`SHA256SUMS` file with "hash  name" lines). A running Windows .exe can be renamed but not overwritten. On Linux a rename
leaves running processes with the old file open. A copy installed from the .deb (`/usr/bin/snow`) belongs to the package
manager.

## Decision
- The newest release is read from GitHub's releases API (`tag_name`, `html_url`, `assets[name, browser_download_url]`);
  a 404 means there is no public release yet. Versions are compared without pre-release or build suffixes.
- The file for this system is downloaded next to the installed copy, checked against `SHA256SUMS`, then renamed into
  place. On Windows the running exe is first moved aside to `<name>.old` (removed on the next update).
- A .deb install is not replaced: the new .deb is saved to Downloads and opened in the software installer.
- With `selfUpdate` on (the default for new installs since 6 Dec 2026), the host installs an update when no game and no
  download runs, then asks to be restarted.
- The app must not go on as the old version: a single-file .NET program loads its assemblies from its own file when they
  are first needed, and finds that file by path. After the rename the path holds the new version, so the first use fails
  (seen on Linux on 12 Dec 2026: an app in the tray since login crashed in `HarfBuzzSharp` when its window first opened;
  .NET's loader does the same on Windows). `ProgramFile` notes the file's time and size at the start and tells when it changed.
  - After installing an update the app restarts with `--tray` as soon as its window is closed and nothing is going on
    (`SnowHost.Idle`: no game, no cloud save sync after one, no download, no command; and no join).
  - Opening the window of a replaced app restarts it first, with the window or the `snow://` link. Only when the window
    was already open once and something is going on does the old one show, since its parts are loaded.
  - With the window open, the "Restart" button stays the user's choice.
- `SNOW_UPDATE_SOURCE` points at another releases-API URL or a local JSON file of the same shape, for testing.

## Consequences
A failed update leaves the installed Snow untouched.

## Where
- `src/Snow.App/SelfUpdate.cs` (`SelfUpdate`)
- `src/Snow.App/Host/UpdateChecker.cs`
- `src/Snow.App/ProgramFile.cs`, `src/Snow.Gui/App.axaml.cs` (`RestartsFirst`, `RestartWhenIdle`, `RestartAsync`)

When the background check finds a newer Snow and does not install it itself, it hands the release to the app
(`SelfUpdate.Announce`), and the "Snow updates" page shows **Update** at once instead of "Check for updates". Snow's own update messages in the app carry the next step as a button: **Update** when a new Snow is out, **Restart**
when Snow installed one by itself; both run what the page's button runs. These messages stay until clicked or closed, since they wait for you: hovering does not start a timer for them, and newer messages push out other ones first.
