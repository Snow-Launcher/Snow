# Snow's messages are kept in a file

Status: Accepted

## Context
The Logs page kept Snow's messages (0111) in memory only. Players report a failed join hours later or after restarting
Snow, and the line that says why (`Battlefield 3: ERR_...`) was gone by then. `errors.log` (0136) has exceptions only.

## Decision
- `GuiReporter` also writes every message to `snow.log` in the log folder, with date and time. Each run starts with a
  line naming Snow's version and the operating system.
- Over 1 MB the file becomes `snow.old.log`, replacing the one before, so at most about 2 MB are kept.
- Players send this file to others, so `SnowLog.Clean` hides values of token, code, password, secret, ticket and signature
  parameters, any run of 48 or more token characters, and email addresses, and writes the user's folder as `~`. Player
  names, server names and what a server gave as a kick reason stay.
- The Logs page lists the files as "Snow, saved" and "Snow, saved (older)". "Snow" stays the live view of this run.
- A file that can't be written is ignored; the live view still has everything.

## Consequences
- `snow serve` without the app still only prints its messages.

## Where
- `src/Snow.App/SnowLog.cs`
- `src/Snow.Gui/Services/GuiReporter.cs`, `src/Snow.Gui/ViewModels/LogsViewModel.cs`
