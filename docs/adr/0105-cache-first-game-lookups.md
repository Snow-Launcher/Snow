# 0105 — Game lookups use the cache first; update checks run once a day

## Status

Accepted.

## Context

EA's network blocked Snow seconds after the app started (ADR 0103). The saved
catalog (`catalog\`) was only read when EA failed, so every game lookup asked
EA for the whole owned-games list and the catalog entry, and the library view
ran a full update check for every installed game each time it loaded,
alongside the daily background check.

## Decision

- A game lookup uses a saved catalog entry younger than a day without asking
  EA; older or missing entries are fetched and saved as before.
- The library view only checks for updates when the last recorded check is
  older than the daily interval, and records what it found in `updates.json`;
  the background checker skips a check that is already done and passes on
  only findings it hasn't reported, so auto-updates aren't queued twice.
- `snow cache clear` and Settings → Storage → "Clear cache" delete the
  caches Snow can rebuild (catalog, covers, avatars, DLC lists, map pictures,
  rank icons, the saved library list, the last update check). Sign-in,
  licenses, identity, saved entitlements, settings, bookmarks, cloud saves,
  downloads and saved art stay.

## Consequences

A change in EA's catalog (rare: install folder, executable) reaches Snow up to
a day late. Clearing the cache makes the next start fetch everything again.
