# Errors go to a log file with their full details

Status: Accepted

## Context
A failed background task showed `Something went wrong: <message>` as a notification and wrote the stack trace only to
stderr, which nobody sees when the app is started from the Start menu or the app menu. A user's bug report then had the
one-line message and nothing to find the failing code with (a NullReferenceException report from Arch Linux needed
several rounds of guessing).

## Decision
- `ErrorLog.Write` appends each failure to `errors.log` in the log folder (`%LocalAppData%\Snow\logs`,
  `~/.local/share/Snow/logs`): time, Snow's version, what failed and the full exception with its stack trace.
- It is called for failed background tasks (`UiTask`), unobserved task failures and crashes
  (`AppDomain.UnhandledException`).
- It is also called for a download job that fails with an exception (`DownloadJobs`), so an install that stops on a file
  it can't write says which file and where. It lives in `Snow.App` for that.
- The notification stays short: it still shows only the message.
- The Logs page lists every `.log` file in that folder, so the file shows up there as "errors" without a change to it.
- Over 1 MB the file starts over, so it can't grow without limit.

## Consequences
A user can copy `errors.log` from the Logs page (or open the folder) and send it with a bug report.

## Where
- `src/Snow.App/ErrorLog.cs`
- `src/Snow.App/DownloadJobs.cs`, `src/Snow.Gui/ViewModels/UiTask.cs`, `src/Snow.Gui/App.axaml.cs`, `src/Snow.Gui/Program.cs`
