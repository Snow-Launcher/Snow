# Cloud saves use EA's cloud sync service the way the EA app does, and never lose a local file

Status: Accepted

## Context
EA keeps game saves in its cloud sync service (`cloudsync.juno.ea.com`). The EA app takes a read or write lock on a
game's save, reads its manifest, asks for signed storage URLs per file (requests keyed "0", "1", ...), and transfers
the files. A 404 for the manifest means the game was never saved to the cloud. Files are named and checked by MD5, and
EA's client stores them gzip-compressed; the manifest records each file's own size and MD5. Which files belong to a
save comes from EA's catalog (the save rules), and a game's cloud folder is `<master title id>_<multiplayer id>`. A lock
that EA's client takes is held for minutes. MD5 is used here only as a checksum the service demands, not for security,
so the analyzer rule CA5351 is disabled in the cloud-save files.

## Decision
- Before a game starts, newer cloud files are fetched; after it ends, the files it changed are uploaded. Snow releases
  the lock after every sync instead of holding it.
- Which copy wins is decided per file from both sides and the MD5 each file had at the last sync (kept per game in
  `LocalAppData/Snow/cloudsaves`).
- After an upload, the last-sync MD5 is recorded only for the files uploaded and the files already equal on both
  sides. A file the cloud has newer, or one left undecided, keeps its old record; otherwise the next start would take
  the stale local copy for the newer one and upload it over the cloud's.
- When only the user can tell (changed on both sides, or never synced), Snow asks, like the EA app: zenity or kdialog
  on Linux, a small Windows Forms window on Windows, or the terminal the launch came from. zenity: OK = Cloud (exit 0),
  extra button = This PC (exit 1), Cancel/timeout = not now. kdialog: Yes = Cloud (0), No = This PC (1), Cancel = not
  now (2). No answer within two minutes means "not now": the game starts with the files it has and nothing syncs.
- A local file is never lost: before one is replaced it is copied to
  `LocalAppData/Snow/cloudsaves/backups/<game>/<time>/` (the latest 10 kept), and so is a cloud copy that an upload
  replaces when both sides changed.
- Downloads are checked against their MD5 (also after gunzip, since storage may hand them out compressed) and written to
  a temporary file first, then moved into place.
- Uploads store files gzip-compressed, as EA's client does. File contents go up first and the manifest last, so a
  failed upload leaves the cloud save as it was. A forced upload also re-sends files the cloud already has, which repairs
  its stored copy.
- Only one sync runs at a time, for any game. Sync around a game's run never throws: a failed sync must not stop the
  game.
- VU runs on BF3's files but does not sync BF3's saves.
- On by default; off as a whole (`cloudSaves`) or per game.

## Consequences
Saves are compatible with the EA app on other machines. Backups grow the disk use a little. A sync failure is silent to
the game start, so the user may play on older files.

## Where
- `src/Snow.App/CloudSaves.cs` (`CloudSaves`)
- `src/Snow.App/CloudSave/CloudSyncClient.cs` (`CloudSyncClient`, `CloudSaveLock`)
- `src/Snow.App/CloudSave/CloudSaveComparer.cs`, `src/Snow.App/CloudSave/CloudSaveStore.cs`, `src/Snow.App/CloudSave/SaveRoots.cs`
- `src/Snow.App/SaveConflictDialog.cs` (`SaveConflictDialog`)
- `src/Snow.App/SnowHost.cs` (game-ended handler)

Within Snow one sync at a time takes EA's lock, the check before a start included: when Battlelog restarts a game for a
server switch, the upload after it closes and the check before the new start would otherwise collide. When EA answers
409 (locked), Snow asks again after 3 and 6 seconds before it gives up for this time.
