# One token-bucket speed cap is shared by every download in the process, applied on the wire

Status: Accepted

## Context
Users want to limit how much bandwidth Snow takes. A download runs many parallel ranged connections, several jobs can
run at once, and the cap must be changeable while downloads run (the host switches it while a game is running).

## Decision
- `DownloadThrottle` is a token bucket of `BytesPerSecond`, refilled continuously and holding at most one second's
  worth. 0 means no cap. Snow has one instance, so all connections of all jobs share the cap, and a change applies to
  the reads that follow.
- Streams are wrapped before decompression, so the cap counts bytes on the wire.
- Under a cap, reads are cut to an eighth of the rate (at least 4096 bytes) so the waits stay short and even. A single
  read bigger than a second's worth is let through and puts the bucket into debt, so it cannot block forever.
- `DownloadLimit.Parse` reads caps as text: `5M`, `500K`, `2.5MB`, `1G`, `0`/`off`; a bare number means MB/s.

## Consequences
- The cap is global, not per job; there is no fair share between jobs beyond what the bucket gives.
- The CLI applies the saved cap at start; `serve` applies its own and changes it while a game runs.

## Where
- `src/Snow.Content/Download/DownloadThrottle.cs` (`TakeAsync`, `Throttled.ReadAsync`)
- `src/Snow.Content/Download/DownloadLimit.cs` (`Parse`)
- `src/Snow.Content/Download/ZipDownloader.cs` (where the throttle wraps the response stream)
- `src/Snow.Cli/Program.cs`
