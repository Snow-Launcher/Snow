# Installs, updates and repairs trust CRCs over sizes and never re-run a registered game's touchup

Status: Accepted

## Context
A game's touchup (its own installer step) registers it; under Wine re-running it fails in its Game Explorer step on an
existing entry. Game servers kick the PunkBuster client a game ships with. EA's installer data names a version for most
games, but BF3 and Hardline have neither a recorded build nor an installer-data version. A same-size file change shows
only in the CRC, and a size match cannot tell a half-written file from a finished one. Games rewrite some files the
player owns (settings, key bindings); EA's build ships defaults for them. BF4/BFH DLCs carry their own installer step
whose paths are relative to the game folder. A DLC's marker file exists even while its download is paused.

## Decision
- Setup makes a game playable: Wine prefix and DXVK (Linux), touchup unless already registered (`snow touchup` still
  runs it on demand), OOA license, and PunkBuster for BF3/BF4/Hardline. A PunkBuster failure is not fatal; `snow pb`
  retries.
- Update detection uses the build Snow recorded, else the installer data's version, else a size comparison of every
  file against the live build, after which the build is recorded so the next check is instant. DLCs are checked the
  same way.
- A failed install, update or repair stays in Downloads and blocks Play, as it may have left files half replaced. An
  update or repair that failed without marking the files as mid-update (refused because the game ran, say) touched
  nothing: Clear removes it and it doesn't block Play. DLC updates and the DLC part of a repair mark the game folder
  mid-update too (the base game's build record is written first and would otherwise clear the mark), so a failed DLC
  download keeps blocking Play; the next update then re-checks the base game's files by CRC. Retrying a failed job
  forgets that an earlier run left the files alone.
- `update <game> --check --verbose` lists the files an update would download, with their size: the same comparison of
  the installed build's and the live build's zip directories (name and CRC) the update itself uses.
- Updates download changed or missing files in the languages on disk, checking existing files by CRC when the build is
  known to differ. Player-owned files the game rewrites are left out once they exist: those Snow knows per game, and
  those the manifest tells the patcher to ignore (`<patching><ignore>` in DiP, `<metadata><ignore>` in older
  manifests: Crysis 2 `system.cfg`, Dragon Age `DAOriginsConfig.xml`, Crysis Warhead `Default.lng`, and 2042's EA
  anti-cheat launcher, which updates itself).
- The manifest's `forceTouchupInstallerAfterUpdate` (set by almost every game) is not followed: re-running the touchup
  after an update is what fails under Wine (above).
- Before an update downloads anything, it removes the files
  the new build no longer has: those in the installed build's archive index that the new one lacks, and those the new
  manifest's `<delete>` lists name (files or whole folders the EA patcher removes, such as The Sims 4's old runtime
  DLLs or Dragon Age's `/data/launcher`). A file the new build contains or the manifest ignores is never removed, nor
  anything outside the game folder; folders left empty go too. Files the installed build never had (saves, settings,
  Snow's records, DXVK, PunkBuster, DLC folders) stay. When the installed build isn't known, the three newest older
  builds EA lists stand in for it: what any of them had and the new one lacks is removed. EA gives no version for BF3's
  older builds, so a copy from Steam or the EA app is never recognised, and until 12 Dec 2026 its `Update/Patch` stayed
  (BF3 then says "Your game data is corrupt"). A repair does the same check, for games updated before that. Until 13 Dec
  2026 this came after the download, so one file that couldn't be written skipped it, and BF3 needed room for 25 GB twice.
  It runs after the permission check (below) and once the new build's file list and `installerdata.xml` are read from EA,
  so an update that can't start removes nothing. One that stops halfway leaves the game marked as unfinished, which blocks
  Play; that was so before too, as files are replaced in place. The next one still knows the old build.
  Until 10 Dec 2026 nothing was removed: BF3 1.6.0.1 moved its 2015 `Update/Patch` and
  `Update/Xpack1` into `Data`, and the leftover folders would have been loaded on top of the new data.
- Downloads into a folder with existing game files (another download, a copy, the EA app's) reuse them after a CRC
  check. Free space is checked first, counting files of the right size as present, with a margin.
- Only the user's language is downloaded unless others or all are asked for; a later switch downloads the new one.
- Repair checks every file of the base game and installed DLCs by CRC, re-downloads broken ones, then redoes license,
  PunkBuster and DXVK (not the touchup).
- A DLC counts as installed when its marker file exists and Snow did not leave its download unfinished.
- The download queue runs one job at a time, persisted in `LocalAppData/Snow/downloads.json` so a restarted host resumes;
  progress is reported at most a few times a second. A job is started only if it is still queued when the queue takes
  it (a cancel or pause in between wins). A job that finished counts as done even if it was cancelled in the moment
  after: its files are complete and are not deleted.
- Following a queued job from the command line exits 0 when it is done, 1 when it failed or was cancelled, 3 when it is
  paused (at once when the job it joins is already paused) and 130 when the follower stops watching.

A DLC can become part of the base game: BF3 1.6.0.1 (10 Dec 2026) ships every expansion's files in its own `Data`, newer
than the 2016 DLC downloads EA still serves, which would load over them from `Update\XpackN`. After a base install, a base
update to another build, and on repair, each owned DLC's live archive is compared with the base build's: when the base
build has every DLC file (by path; the DLC's `package.mft` and `__Installer` don't count), the DLC is recorded as part
of the game (`in-base-game` in `snow-dlc-builds.txt`), its own folder is deleted (only a folder inside the game's,
never the game folder, where BF4 and Hardline DLCs land), and it counts as installed: no download, update, repair or
Uninstall for it; the game page says "Part of the game". If a later base build no longer has its files, the record is
dropped and the DLC is separate again. The record is only written when Snow installs, updates or repairs, so a DLC
also counts as part of the game when the game's own `Data\Win32\Levels` has a map of its pack: the EA app, Steam or an
older Snow may have installed that build. Otherwise Snow would offer the old download, which loads over the new files.
If the DLC's own folder is still there, the game page says so and offers Uninstall for that old copy; a repair removes it.
For BF3 an update to another build and a repair also delete `Update\XpackN` whenever the new build has maps of
pack N in `Data\Win32\Levels` (`RemoveOldBf3Packs`), without looking at the DLC: it may not be on this account, or an earlier
removal may have failed after the DLC was already recorded as part of the game.

The EA app's installer gives some folders their own permissions, with write access for administrators only: seen on 13 Dec
2026 on a BF3 from 2024, `__Installer` and `Update\Xpack2` to `Xpack5`. Its update to 1.6.0.1 replaced the game's files,
failed on `__Installer/installerdata.xml`, and so never reached the removal of old files; Snow's own records in
`__Installer` were lost without a message. Before an update, a repair, a DLC or language download, removing a DLC,
moving the game or downloading it into a folder that already has it,
`GameFolderAccess` asks Windows for each folder of the game whether the user may add files there. If one refuses, the
app explains it and asks, then Snow runs itself once with admin rights (`--allow-game-folder`, so the UAC prompt names
Snow and not `icacls`) and gives the user change rights on the whole game folder. Existing permissions stay. Without the
permission nothing is started, so the game stays playable as it was. An automatic update never asks: it becomes a
notification, and the question comes when the user clicks Update.

DLC files land differently per game. Battlefield 3 DLCs install into `Update\XpackN`, with their files at the root of the DLC zip. Battlefield 4 and Hardline DLCs install into the game folder itself, and their zip already carries the `Update\XpackN` folder.

## Updating, repairing and played games

Games rewrite files of their build while they are played (BF1942 keeps 53 settings files in `Mods/<mod>/Settings`;
its manifest ignores only the four server configs). As the EA app does, nothing is kept per game by hand:
- The update check compares builds and versions, never files (ADR 0022).
- An update downloads only what changed between the installed build and the new one: both builds' archive indexes
  are compared by CRC (the installed build is the recorded build id, or the build whose version the manifest names),
  plus files missing on disk. Files the player changed stay unless EA changed them too. If the old build can't be
  found or read, the update compares the files on disk instead.
- A repair replaces every file that differs from the build, except the manifest's `<ignore>` entries, so played
  settings are reset as the EA app's repair does.

## Consequences
Updates never overwrite player settings; checks are slow only once per game.

## Where
- `src/Snow.App/Install/GameSetup.cs`, `src/Snow.App/Install/GameUpdates.cs` (`NeededEntriesAsync`, `RemoveDropped`), `src/Snow.App/Install/DroppedFiles.cs`, `src/Snow.App/Install/DlcsInBase.cs`, `src/Snow.App/Install/OfferDownloader.cs`, `src/Snow.App/Install/GameFolderAccess.cs`
- `src/Snow.Core/Game/InstallerManifest.cs` (`KeepWhenPatching`, `IsKeptWhenPatching`, `DeleteWhenPatching`, `IsDeletedWhenPatching`)
- `src/Snow.App/InstallService.cs`, `src/Snow.App/LibraryService.cs` (`LibraryService.FindDlcsAsync`)
- `src/Snow.App/DownloadJobs.cs` (`DownloadJobs`, `Requeued`, `StillQueued`)
- `src/Snow.App/Host/HostDownloads.cs` (`QueueAndFollowAsync`, `FollowExit`)
