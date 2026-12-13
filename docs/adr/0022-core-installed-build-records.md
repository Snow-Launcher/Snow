# Snow records installed builds, DLC builds and languages in the game's __Installer folder

Status: Accepted

## Context
Snow needs to know which EA build is on disk to offer updates and repairs, which DLCs are complete, and which
languages were downloaded. Newer games name their version in `installerdata.xml` (`<gameVersion version="..."/>`);
older manifests carry it as `<game gameVersion="...">`. A feature flag says whether the EA app compares that version
with the catalog's: `useGameVersionFromManifest` (DiP) or `useGameVersionFromManifestEnabled` (older manifests and
some DiP ones such as Crysis Warhead). Dragon Age, Dragon Age II and Crysis 2 set it to 0; Hardline sets it to 1; BF3,
Dead Space and Medal of Honor have no such flag. A DLC's files live inside the game folder. DLCs may also come from elsewhere (the EA app),
without Snow's records. Snow can download only chosen languages.

## Decision
- `__Installer/snow-build.txt`: `build=<EA build id (a CDN path)>` and `version=`; else the installer data's version,
  taken only when the manifest's flag allows it (a DiP manifest without the flag counts as allowing it, an older one
  without it does not, so BF3 keeps the size comparison and Hardline now uses `1.4.0.10`).
- `manifest=` in the same file is the manifest's own `gameVersion` at that time. Steam and the EA app update a game without
  touching Snow's record, which went on offering an update the game already had (Battlefield V and The Sims 4, Dec 2026).
  When the manifest now says another version, the recorded build no longer counts and the manifest's version does,
  except during an unfinished update, whose new manifest may already be there. It isn't compared with `version=`,
  since EA's catalog can name a version differently.
- A record without `manifest=` (before 0.2.3) is moved to the live build when the manifest has the live version and the
  record another one. The same version under another build id stays an update.
- `__Installer/snow-dlc-builds.txt`: `<offer id> <build id>` lines. A `.snow-incomplete` file sits in a DLC's folder
  while it downloads (kept when paused or cancelled). A DLC is complete when it has no marker; its files are taken as
  they are, recorded or not. Until 10 Dec 2026 a game with any DLC record also needed one for the DLC, so a DLC that
  came from elsewhere (Hardline's Getaway with a Steam copy) showed as not installed once Snow had recorded the others.
- `__Installer/snow-languages.txt`: languages Snow downloaded; no file means all (a full download).

## Where
- `src/Snow.Core/Game/InstalledBuild.cs` (`InstalledBuild`)
- `src/Snow.Core/Game/GameLanguage.cs` (`Installed`, `RecordInstalled`)

When a game has neither a recorded build nor a trusted version (installed by the EA app or by hand), its manifest's
`gameVersion` is compared with EA's live build even without `useGameVersionFromManifest`: equal versions mean up to
date (the build is recorded then), so a played game's rewritten settings can't look like an update (BF1942's
manifest and live build are both 1.6.20.0). Only differing or missing versions fall back to comparing file sizes.
