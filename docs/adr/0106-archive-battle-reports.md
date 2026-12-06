# 0106 — Snow archives battle reports on disk

## Status

Accepted.

## Context

Battlelog deletes old battle reports (many older BF3 reports already answer
as broken), and Snow kept reports only in memory, so a deleted report was
gone for good. The report JSON also carries more than Snow shows (assists,
accuracy, kill streak, heals, revives, skill; for the player's own report
shots fired and hit, vehicles, unlocks).

## Decision

Every listed report is written to `%LOCALAPPDATA%\Snow\battlereports\<game>\
<reportId>-<personaId>.json` with its list entry; the first time its details
are fetched, Battlelog's complete raw JSON is stored with it, unparsed, so
later features can read fields Snow doesn't use yet. Details come from the
archive once stored. After each listing Snow fetches missing details in the
background, one report a second. Reports Battlelog no longer lists still
appear from the archive. Expired or broken reports aren't stored as details.

The archive is not a cache: "Clear cache" leaves it alone.

## Amendment: the archive is shown first

The reports screen waited for Battlelog before showing anything, even with
every report already on disk. It now shows the saved reports at once and
replaces them with Battlelog's list when that arrives; a listing that takes
longer than 45 s falls back to the saved reports.
