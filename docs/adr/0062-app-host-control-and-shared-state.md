# A second snow hands its work to the running host over a user-only pipe, and shared state lives in files

Status: Accepted

## Context
A game started in a separate process would be invisible to the running host (`snow serve` or the app): it would not
share its LSX or show up in the user's status. The CLI creates a new session per command, and several processes (CLI,
host, app) read and change the same settings, tokens and bookmarks. EA may rotate refresh tokens, so spending one
refresh token twice makes the loser fail. The app restarts its host when switching accounts.

## Decision
- Host control is a local pipe only the current user can open, one job per connection: the command as one JSON line,
  then the host's messages as "I " / "W " lines, progress as "P files|total|bytes|totalBytes|file", questions as
  "Q {json}" answered by "A <choice>", and finally "X <exit code>". Closing the connection cancels the job (except a
  queued download, which keeps running). Checking for a host connects and hangs up; the host ignores empty connections.
  A pipe the check may not open (the host runs as administrator, the caller doesn't) counts as a running host, so
  nothing starts a second one beside it; handing work to it reports that both must run the same way. A connection that
  closes after its job has finished cancels nothing.
  The waiting pipe is closed when the host stops, so the next host does not mistake it for another running Snow.
- Settings are read from the file on every load, so a `snow settings` change made while the host runs counts from the
  next read; the host re-reads them when told.
- Files that several processes read and write (settings, cloud-save state, known friends, server bookmarks, archived
  battle reports) are written whole to a uniquely named temp file next to them and then moved over the old one
  (`AtomicFile`). A reader sees the old file or the new one, never a half-written one, so a read during a write no
  longer yields defaults that the next save writes back. On Windows the move fails while another process has the file
  open, so it is retried for about half a second.
- Reading settings retries a locked or unreadable file for about half a second. Loading then gives up and returns the
  defaults, so the app still starts, but a change (`Update`) fails instead, so those defaults are never written over
  the real file. A settings file that is not empty and does not parse is copied to `settings.json.bad` before
  anything is saved over it, so a damaged or hand-edited file is never lost to defaults. An empty file counts as
  defaults. Refusing to save over a damaged file would leave every setting unchangeable until the user repaired it.
- Changing settings is a read-modify-write under a lock: `ISettingsStore.Update` (and `Save`) hold `settings.json.lock`
  opened with `FileShare.None`, which .NET maps to a sharing lock on Windows and to `flock` on Linux, so the app, the
  host and the CLI change settings one at a time and none loses another's change. A process waits up to 5 seconds for
  the lock and then goes ahead without it, so a stuck or unwritable lock file cannot stop Snow. Loading takes no lock,
  since the move makes reads safe and the lock is not reentrant; the lock file is never deleted, because deleting it
  would let two processes lock different files on Linux. Every change in Snow goes through `Update`; `Save`
  is left for writing a whole record.
- Token refreshes run one at a time, process-wide (one gate for every session object), and re-check after acquiring the
  gate; a token is refreshed when it expires within two minutes. Offline, a game starts with the saved token even if
  expired.
- One HttpClient for refreshes and one connection pool for every SAL client, with connections renewed every 5 minutes
  so a host running for days follows DNS changes.

## Consequences
Everything a user does from the terminal while the host runs shows up in the host's status and queue.

## Where
- `src/Snow.App/HostControl.cs` (`HostControl`), `src/Snow.App/Host/HostCommandRunner.cs`, `src/Snow.App/Host/HostDownloads.cs`
- `src/Snow.App/SnowSession.cs` (`SnowSession`)
- `src/Snow.App/SnowSettings.cs` (`SettingsStore`)
- `src/Snow.Core/IO/AtomicFile.cs` (`AtomicFile`), used by `src/Snow.App/CloudSave/CloudSaveStore.cs`,
  `src/Snow.App/KnownFriends.cs`, `src/Snow.App/ServerBookmarks.cs` and `src/Snow.App/BattleReportArchive.cs`
