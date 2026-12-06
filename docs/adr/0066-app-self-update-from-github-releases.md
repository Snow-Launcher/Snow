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
- `SNOW_UPDATE_SOURCE` points at another releases-API URL or a local JSON file of the same shape, for testing.

## Consequences
A failed update leaves the installed Snow untouched.

## Where
- `src/Snow.App/SelfUpdate.cs` (`SelfUpdate`)
- `src/Snow.App/Host/UpdateChecker.cs`

When the background check finds a newer Snow and does not install it itself, it hands the release to the app
(`SelfUpdate.Announce`), and the "Snow updates" page shows **Update** at once instead of "Check for updates". Snow's own update messages in the app carry the next step as a button: **Update** when a new Snow is out, **Restart**
when Snow installed one by itself; both run what the page's button runs. These messages stay until clicked or closed, since they wait for you: hovering does not start a timer for them, and newer messages push out other ones first.
