# State files are written through a temporary file and a rename

Status: Accepted

## Context
Snow keeps its state in small files that the app and the terminal both read: `wine.json`, the download queue, the
active account, the LSX identity and entitlements, licenses, installed-build records and update checks. Several were
written in place. A crash, or a reader at the wrong moment, then sees a half-written file and falls back to defaults
without a word: the Wine setup or the download queue is gone. A helper that writes atomically existed in the app layer
and was used by only some stores.

## Decision
- `AtomicFile` lives in Core (`Snow.Core.IO`) and writes text, lines or bytes to a temporary file next to the target,
  then moves it over the target, retrying the move briefly while another process has the file open.
- Every file that holds state the user would miss goes through it. Caches that are rebuilt from the network
  (covers, avatars, catalog and server-list caches) and files written once by setup steps keep plain writes.

## Consequences
- A reader sees the old file or the new one, never a mix.
- Since `wine.json` is replaced, its modification time changes on every save; the app's reload on change
  ([0117](0117-core-switching-a-games-runner.md)) relies on that.
- The cached Wine settings are one immutable snapshot of settings and modification time, so a reload from another
  thread can't hand out a half-updated or empty cache.

## Where
- `src/Snow.Core/IO/AtomicFile.cs`
- `src/Snow.Core/Platform/WineConfig.cs`, `src/Snow.Core/Platform/Wine.cs`, `src/Snow.Core/Auth/AccountStore.cs`,
  `src/Snow.Core/Game/InstalledBuild.cs`, `src/Snow.Core/Game/SteamCopy.cs`
- `src/Snow.App/DownloadJobs.cs`, `src/Snow.App/LsxAccountFactory.cs`, `src/Snow.App/LicenseChecks.cs`,
  `src/Snow.App/UpdateWatch.cs`, `src/Snow.Activation/LicenseStore.cs`, `src/Snow.LocalServer/EaClientRedirect.cs`,
  `src/Snow.Content/Library/EaBlock.cs`
