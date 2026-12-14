# Games are downloaded entry by entry from EA's CDN ZIP with HTTP range requests, CRC-checked and resumed by file size

Status: Accepted

## Context
EA serves each game build as one large ZIP on its CDN, behind a signed URL with a short-lived `verify` token. A ZIP's
central directory (its file index) sits at the end of the file. The End Of Central Directory record (EOCD, signature
`0x06054b50`) lies within the last 22 + 65535 bytes (the maximum ZIP comment), and the ZIP64 locator (`0x07064b50`)
and ZIP64 EOCD (`0x06064b50`) sit just before it. Archives over 4 GB use ZIP64: any field stored as the `0xFFFF` /
`0xFFFFFFFF` sentinel has its real value in the ZIP64 EOCD record or in an entry's ZIP64 extra block. A local file
header's name and extra-field lengths can differ from the central directory's, so an entry's data offset is only known
after reading its local header (29 bytes plus those fields). ZIP stores raw DEFLATE without a zlib header.

Some servers disable HEAD. A range of 0-0 returns `Content-Range: bytes 0-0/<total>` and also proves the server honours
ranges. An empty entry has no data to fetch, and a range of 0..-1 is invalid.

## Decision
- `RemoteZipArchive` probes the size with a 0-0 range GET, fetches the last `22 + 65535 + 20 + 56` bytes to find the
  EOCD and any ZIP64 records, and fetches the central directory separately when it starts before that tail. Listing a
  multi-GB archive costs a couple of small requests.
- `ZipDownloader` reads each entry's local header, range-GETs only that entry's compressed bytes, inflates them with
  `DeflateStream` (or copies a stored entry), writes to disk and verifies the CRC-32 (IEEE 802.3, polynomial
  `0xEDB88320`). Empty entries are created without a request. A file that fails the CRC check is deleted before the
  error is raised: at full length it would otherwise pass the size check of a later resume.
- Each network read has a 60-second stall timeout that resets before every read (waiting for the speed cap does not
  count), so a stalled connection fails and retries instead of hanging. An entry is tried up to 5 times with backoff of 0.5 s, 1 s, 2 s, 4 s (capped at 8 s); progress
  reported by a failed attempt is taken back with a negative report before the retry. `HttpRetry` treats an
  `OperationCanceledException` as transient only when the caller's token was not cancelled, i.e. when it came from the
  internal read timeout.
- `GameDownloader` fetches up to 16 entries in parallel, each an independent ranged GET. It resumes by size: a file
  already on disk at its exact uncompressed size counts as done (or is CRC-checked with `VerifyExisting`); a partly
  written file has the wrong size and is fetched again whole. Progress is reported at most every 100 ms across all
  workers, so big files still move the bar.
- Every entry name goes through `SafeDestination`, which rejects paths that escape the target folder (zip-slip).
- The CLI never prints the `verify` token; `download-info` redacts it.

## Consequences
- No full-archive download or temporary copy is needed, and partial installs (one language, a DLC, a repair) are
  cheap.
- A corrupted file with the right size is only found with `VerifyExisting` (`update --verify`, repair).
- Signed URLs expire, so long downloads depend on resolving a fresh URL when needed.

## Where
- `src/Snow.Content/Download/RemoteZipArchive.cs` (`ReadEntriesAsync`, `GetTotalSizeAsync`, `ApplyZip64Extra`)
- `src/Snow.Content/Download/ZipDownloader.cs` (`DownloadEntryAsync`, `ResolveDataOffsetAsync`, `CopyHashingAsync`)
- `src/Snow.Content/Download/GameDownloader.cs` (`DownloadAsync`, `SafeDestination`)
- `src/Snow.Content/Download/HttpSupport.cs` (`HttpRetry.IsTransient`)
- `src/Snow.Content/Download/Crc32.cs`
- `src/Snow.Cli/Commands/GameFileCommands.cs` (`DownloadInfoAsync`, `RedactVerify`)
