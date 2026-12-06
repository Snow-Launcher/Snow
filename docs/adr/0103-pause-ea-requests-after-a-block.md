# 0103 — Snow pauses EA requests after EA's network blocks it

## Status

Accepted.

## Context

EA's edge network (Akamai) answers a burst of requests to the service aggregation
layer (SAL) with an "Access Denied" web page and HTTP 403. Every part of Snow
(library, update checks, presence, avatars, the Steam link handler, the game's
LSX questions) retried on its own schedule, so the requests kept coming and the
block didn't lift. During a block, launches failed too: the game asked LSX for
the player's identity and entitlements, and both came from SAL.

## Decision

- The first block page marks EA as blocked for 5 minutes in
  `%LOCALAPPDATA%\Snow\ea-blocked.txt`. Until then every SAL request in every
  Snow process (app and CLI) fails at once with a message saying when Snow will
  ask again, without contacting EA.
- LSX answers identity and entitlement questions from what it saved the last
  time EA answered (`identity-<account>.json`, `entitlements\`), so games
  launched before still start during a block. The game lookup already falls back
  to `catalog\`.
- The Steam link handler (ADR 0102) remembers Steam app id → game and folder in
  `steam-games.json`, and hands known games straight to the app without asking
  EA. If the app isn't running, the handler starts it in the tray and hands the
  launch over, so a game started from Steam gets friends and avatars too.

## Consequences

For 5 minutes after a block, nothing in Snow can refresh from EA, even if the
block lifts sooner. A game whose identity or entitlements were never saved
still can't start while EA is blocking.
