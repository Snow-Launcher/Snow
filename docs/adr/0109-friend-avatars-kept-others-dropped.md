# 0109 — Friends' avatars are kept and refreshed; others are dropped after a week

## Status

Accepted.

## Context

Snow saved every player picture it showed (scoreboards, server lists, profiles)
forever and never fetched it again, so the folder only grew and a friend's new
avatar never showed.

## Decision

Each time the presence connection loads an account's friends, their pds are
written to `%LOCALAPPDATA%\Snow\friends-known.json`, per account, so friends of
every signed-in account count once that account has been active. A friend's
saved picture older than a week is shown at once and fetched again in the
background (once per run, through the usual limits). At app start, any other
saved picture or "no picture" marker older than a week is deleted, except the
account pictures; nothing is deleted while no friends list has been recorded.
