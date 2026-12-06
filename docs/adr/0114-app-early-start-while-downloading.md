# Early start: download a game's required chunks first and unlock Play once they are on disk

Status: Deferred (after 0.1.0; decided 6 Dec 2026, not built for the first release)

## Context
Origin and the EA app can start some games before the whole download is done ("progressive installation"). Snow
downloads every file of the build ZIP in the order of the ZIP's central directory, 16 at a time
(`GameDownloader.DownloadAsync`, `Parallel.ForEachAsync`), and keeps Play blocked while any install job for the game
is queued, running, paused or failed (`DownloadJobs.BlockingLaunch`).

### What the manifests say
DiP 4.0 manifests (`__Installer/installerdata.xml`) of games built for it have a `<progressive>` block under
`<installMetaData>`: `<chunk index="N" name="..." required="required|recommended">` with `<include>` lines that name
files, folders (`__Installer/`) or wildcards (`paks\Win64\pc_all*.opt.starpak`), with `/` or `\`, and sometimes
with a leading `/`. `InstallerManifest` reads no part of it today. Checked read-only on this machine:

| Game | `dynamicContentSupportEnabled` | `<progressive>` | chunks (required / recommended) |
|---|---|---|---|
| Battlefield 2042 (installed, 112 GiB) | 1 | yes | 44 / 52 |
| Battlefield 1 (manifest only) | 1 | yes | 23 / 31 |
| Battlefield V (manifest only) | 1 | yes | 18 / 26 |
| Apex Legends (manifest only) | 1 | yes | 1 / 1 |
| Battlefield 4, The Sims 4, Dead in Bermuda, Medal of Honor: Pacific Assault, a DR_ bundle | 0 | no | - |
| Battlefield 3, Hardline, BF1942 and other `<game manifestVersion="2.x/3.0">` manifests | - | no | - |

So the flag `dynamicContentSupportEnabled="1"` and the `<progressive>` block go together in every manifest seen.
BF3, BF4 and Hardline, the games Snow is mostly used for, cannot start early.

Battlefield 2042 on disk, files matched against its chunks (first chunk that names a file wins):
- required 62.7 GiB, recommended 49.2 GiB, in no chunk 0.01 GiB (EULA/help files, `Core/activation*.dll`).
  Play could unlock at about 56 % of the download.
- Chunk 0 `__files__` (0.84 GiB) holds the exe, the anti-cheat installer, `Data/chunkmanifest`, `version.json` and
  `__Installer/`; chunk 1 `__initfiles__` the Frostbite init files; chunks 2-15 one `__loc__<Language>` each (all
  marked required, though only the chosen language is needed); two GUID chunks hold most of the rest
  (38.6 and 15.5 GiB).
- Battlefield 1's required chunks are the engine, `frontend`, `globals`, `persistence`, `ui` and the MP levels of the
  base game; its recommended chunks are single-player episodes and the xpack MP levels. The GUID names look like
  Frostbite's own install-chunk ids (guess).

Apex's block names only the exe plus `__Installer/` (required) and the optional high-res `*.opt.starpak` (recommended);
all other files are in no chunk. What Origin did with files in no chunk is not known. Treating them as required is
the safe reading (guess).

### What the game asks over LSX
The Origin SDK has a `PROGRESSIVE_INSTALLATION` facility (sender `PI`) and a `ChunkStatus` event on
`PROGRESSIVE_INSTALLATION_EVENT`. Message names and fields from the open-source SDK reimplementation
`earlyboot/origin-sdk` (`src/protocol/chunk.rs`):
- `IsProgressiveInstallationAvailable ItemId` -> `Available` (bool).
- `QueryChunkStatus ItemId` -> one `ChunkStatus` per chunk: `ChunkId`, `Name`, `ItemId`, `Type`
  (`REQUIRED`, `RECOMMENDED`, `NORMAL`, `ONDEMAND`), `State` (`UNKNOWN`, `PAUSED`, `QUEUED`, `ERROR`, `DOWNLOADING`,
  `INSTALLING`, `INSTALLED`, `BUSY`), `Progress` (0-1), `Size`, `ChunkETA`, `TotalETA`.
- `AreChunksInstalled ItemId` + `ChunkIds` -> `Installed` + the same ids.
- `IsFileDownloaded ItemId Filepath` -> `Downloaded`.
- `QueryChunkFiles ItemId ChunkId` -> `Files`.
- `GetChunkPriority` / `SetChunkPriority ItemId ChunkIds`, `CreateChunk ItemId Files` -> `ChunkId`,
  `StartDownload ItemId`, `SetDownloaderUtilization Utilization` (answered `ErrorSuccess`).

A recorded BFV answer from the real EA client is a `QueryChunkStatusResponse` with two chunks,
both `State="INSTALLED"`, `Progress="1"` and real sizes; other open launchers answer `Available="true"` or
`Available="false"`. ADR 0052 lists BFV sending `IsProgressiveInstallationAvailable`,
`SetDownloaderUtilization` and `QueryChunkStatus` at start-up.

Snow answers today (`LsxServer.DispatchAsync`): `IsProgressiveInstallationAvailable` -> `Available="false"`,
`QueryChunkStatus` -> one fake chunk 0 `INSTALLED`, `AreChunksInstalled` -> `Installed="true"`,
`SetDownloaderUtilization` -> `ErrorSuccess`. `IsFileDownloaded`, `QueryChunkFiles`, the chunk priority calls,
`CreateChunk` and `StartDownload` get no answer. Snow never sends a `ChunkStatus` event. These answers are right only
because a game never runs before its download is complete.

Not verified: which of these requests BF1/BFV/2042 send when chunks are missing, whether they wait for `ChunkStatus`
events, and how they behave when a recommended level is picked before it is on disk. The EA app's "Ready to play"
label at some percent is from memory of Origin and not checked against EA's own documentation.

## Decision (proposed)
1. **Parse.** `InstallerManifest` gains `ProgressiveChunks` (`index`, `name`, `required`/`recommended`, include
   patterns) and `SupportsEarlyStart` (`dynamicContentSupportEnabled` is on and at least one chunk exists). Include
   patterns go through `ManifestPathPattern` (already used for `<patching>`), with `/`, `\`, a leading `/`, folders
   and `*` handled.
2. **Order.** For a full install of such a game, `OfferDownloader` already fetches `installerdata.xml` first (for the
   language filter). It then sorts the selected ZIP entries: required chunks in index order, then files in no chunk,
   then recommended chunks in index order. `__loc__<Language>` chunks of languages the language filter left out
   count as not needed. Updates and repairs keep today's order.
3. **Track.** `GameDownloader` reports finished files (not only bytes). A new `ChunkProgress` in `Snow.App/Install`
   maps each finished entry to its chunk and knows per chunk: bytes total, bytes done, state. The chunk state is kept
   next to the job in `downloads.json` (`ReadyToPlay` and finished chunk indexes), so a restart of Snow keeps it.
4. **Unlock Play.** When every required chunk is complete and checked by CRC, Snow runs the touchup step
   (`GameSetup.SetupAsync`, needs `__Installer/` from chunk 0) and the job shows "Ready to play, downloading
   NN %". `DownloadJobs.BlockingLaunch` stops blocking an `Install` job that is `ReadyToPlay` and still running or
   queued. A paused or failed job still blocks, as the recommended chunks would not come.
   `InstalledBuild.Record` keeps running only at the very end, so update checks and the "installed" state stay as
   they are.
5. **Answer LSX truthfully** for a game whose install job is not done, through a new `LsxAccount.GetChunks`
   delegate (`null` = game complete, keep today's answers):
   - `IsProgressiveInstallationAvailable` -> `Available="true"` while chunks are missing, else as today.
   - `QueryChunkStatus` -> one `ChunkStatus` per manifest chunk with real `Type`, `State` (`INSTALLED`,
     `DOWNLOADING`, `QUEUED`, `PAUSED`), `Progress`, `Size` and an ETA from the current speed.
   - `AreChunksInstalled` -> `Installed="true"` only if all asked chunks are complete.
   - `IsFileDownloaded` -> from the job's finished-file set; `QueryChunkFiles` -> the chunk's matched entries.
   - `SetChunkPriority` / `StartDownload` -> `ErrorSuccess`, and the named chunks move to the front of the queue.
     `GetChunkPriority` -> the current order. `CreateChunk` -> `ErrorSuccess` with no chunk (guess: only used by
     games that build chunks at run time; none seen).
   - A `ChunkStatus` event to each connected game when a chunk changes state, and at most every 5 s while one
     downloads.
6. **Scope.** Only games whose manifest passes `SupportsEarlyStart`, only fresh installs (not DLCs: the BF3 and BF4 DLC manifests seen have no
   `<progressive>` block in the manifests seen), only after it was tested with Battlefield 1 or 2042. Off for
   EA Anticheat games under Wine until anti-cheat is known to accept a partial install (BF 2042 and BF1 now ship
   EA Anticheat files in chunk 0).

## Risks
- A game that trusts `Available="false"` or skips its chunk checks will load a missing level and crash, or report
  "file corruption" (Titanfall 2 under another launcher showed such an error with `Available="false"`, cause not
  proven).
  Mitigation: only games with a `<progressive>` block, and Snow tells the game the truth.
- Frostbite may verify catalogs (`cas.cat`, `layout.toc`) that name data of recommended chunks; if it reads them at
  start-up, early start fails. Only a test shows this.
- Writing files while the game reads others: Snow writes each file once to its final name, so a half-written
  recommended file could be opened by the game. Write to `<name>.snowpart` and rename when the CRC passes.
- The download keeps the disk and network busy while the game runs; `SetDownloaderUtilization` from the game
  should lower Snow's `DownloadThrottle` (Origin's meaning of the value is a guess: 0-1 share of the bandwidth).
- Pausing or cancelling the job while the game runs: pause keeps the game running but answers `PAUSED`; cancel asks
  to close the game first.
- Under Wine the LSX server lives in the host; it already knows the game by content id, so the delegate can find
  the job by the game's install folder.

## Plan
1. `src/Snow.Core/Game/InstallerManifest.cs`: `ProgressiveChunk` record, `ProgressiveChunks`,
   `SupportsEarlyStart`; `ProgressiveChunk.Matches(path)` via `ManifestPathPattern`. Tests with the BF1, 2042 and
   Apex manifests as fixtures (shortened, as ADR 0095).
2. `src/Snow.App/Install/ChunkPlan.cs` (new): builds the order and the entry -> chunk map from manifest, ZIP
   entries and chosen languages; `src/Snow.App/Install/ChunkProgress.cs` (new): per-chunk counters, `ReadyToPlay`.
3. `src/Snow.Content/Download/GameDownloader.cs`: `onFileDone` callback, write to `.snowpart` then rename,
   honour the given order (it already walks the list in order), allow moving entries to the front.
4. `src/Snow.App/Install/OfferDownloader.cs`: use `ChunkPlan` for full installs of `SupportsEarlyStart` games;
   raise `ReadyToPlay`; run touchup at that point via `InstallService`.
5. `src/Snow.App/InstallService.cs` + `src/Snow.App/DownloadJobs.cs`: `ReadyToPlay` on `DownloadJob`,
   `BlockingLaunch` change, chunk state saved with the job, priority hook for LSX.
6. `src/Snow.LocalServer/Lsx/LsxAccount.cs`: `GetChunks` delegate (`LsxChunk` record) and an event source for
   chunk changes. `src/Snow.LocalServer/Lsx/LsxResponses.cs` / `LsxServer.cs`: real answers above and the
   `ChunkStatus` event. `src/Snow.App/LsxAccountFactory.cs`: wire to `DownloadJobs`.
7. `src/Snow.Gui/ViewModels/GameViewModel.cs`, `DownloadsViewModel.cs`: "Ready to play" state and an enabled Play
   button with the remaining percent.
8. Test on Windows first (no Wine, no anti-cheat doubts) with Battlefield 1: start at the required mark, play an MP
   level of the base game, try a single-player episode that is still downloading, record the LSX traffic.

## Consequences
- None until implemented. Once built, only BF1, BFV, 2042 and Apex-style manifests change behaviour; BF3, BF4,
  Hardline and The Sims 4 download exactly as today.

## Where
- `src/Snow.Core/Game/InstallerManifest.cs`, `src/Snow.Content/Download/GameDownloader.cs`
- `src/Snow.App/Install/OfferDownloader.cs`, `src/Snow.App/DownloadJobs.cs`
- `src/Snow.LocalServer/Lsx/LsxServer.cs`, `src/Snow.LocalServer/Lsx/LsxResponses.cs`
- Sources: https://github.com/earlyboot/origin-sdk (`src/protocol/chunk.rs`, `src/protocol/mod.rs`),
  https://github.com/Tratos/refracted (`refracted/src/lsx/server_module.rs`)
