# One speed cap with a fair queue is shared by every download in the process, applied on the wire

Status: Accepted

## Context
Users want to limit how much bandwidth Snow takes. A download runs many parallel ranged connections, several jobs can
run at once, and the cap must be changeable while downloads run (the host switches it while a game is running).

## Decision
- `DownloadThrottle` books every read into one timetable at `BytesPerSecond`: a read waits until its own booking ends,
  so reads are served in the order they came. Unused time is kept for at most 200 ms. 0 means no cap. Snow has one
  instance, so all connections of all jobs share the cap. A change starts a new timetable and releases the reads that
  still wait on the old one.
- Reads never compete for free bandwidth. They did before: stored files read 64 KB at a time and deflated ones 8 KB, so
  at 2 MB/s the small reads always got in first and a stored file starved until its stall timeout threw it away.
- Under a cap, connections get a receive buffer of 1/50 of a second's worth (32 KB to 4 MB) instead of the system's
  growing one, which is 6 MB or more on Linux. Most game files fit in such a buffer whole, so they arrived at full line
  speed before the first read was held back: the average was right, but traffic jumped between almost nothing and the
  whole line. `ZipDownloader` keeps one `HttpClient` per buffer size, because the size must be set before connecting.
- `DownloadBodyStream` applies the 60-second stall timeout to the network read only. Waiting for the cap never counts as a
  stall.
- The speed the app shows is `DownloadStats.BytesReceived`, the same bytes the cap counts. The time left uses the
  unpacked bytes, like the total it is measured against.
- Streams are wrapped before decompression, so the cap counts bytes on the wire.
- Under a cap, reads are cut to an eighth of the rate (at least 4096 bytes) so the waits stay short and even.
- `DownloadLimit.Parse` reads caps as text: `5M`, `500K`, `2.5MB`, `1G`, `0`/`off`; a bare number means MB/s.

## Consequences
- The cap is global, not per job; there is no fair share between jobs beyond the order of their reads.
- The CLI applies the saved cap at start; `serve` applies its own and changes it while a game runs.

## Where
- `src/Snow.Content/Download/DownloadThrottle.cs` (`TakeAsync`, `ReceiveBuffer`)
- `src/Snow.Core/Net/SnowHttp.cs` (`Create`)
- `src/Snow.Content/Download/DownloadBodyStream.cs` (`ReadAsync`)
- `src/Snow.Content/Download/DownloadLimit.cs` (`Parse`)
- `src/Snow.Content/Download/ZipDownloader.cs` (where `DownloadBodyStream` wraps the response stream)
- `src/Snow.Gui/ViewModels/DownloadsViewModel.cs` (`DownloadRowViewModel.Update`)
- `src/Snow.Cli/Program.cs`
