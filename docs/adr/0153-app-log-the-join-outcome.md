# The log says how each server join ended

Status: Accepted

## Context
Many Battlefield 3 joins fail right now, and the failure is silent: the game reaches `State_Connecting` and then the
process vanishes with no `ERR_` alert. The cause is an EA backend bug, not Snow — when a dedicated server's host user
isn't delivered to the client, `Network::initConnApiUserInfoT` dereferences the missing user and faults in `NetHash`
(seen in the before- and after-November-2026 builds; crash dumps 2026-12-22). It is intermittent: each join lands on
a randomly load-balanced Blaze instance, so retrying sometimes works. Players report this as "it just closes".

Snow watches the game's state pipe (`GameWatcher`) and logged each state transition, but nothing summed up whether a
join actually succeeded. The silent crash looked the same in the log as an ordinary shutdown, so there was no way to
count how often joining a given server worked.

Snow can't observe which Blaze instance the game itself picked: the game connects to Blaze on its own, independently
of Snow, so that roll isn't ours to see and we don't guess at it.

## Decision
- `JoinWatch` (Snow.Core) is fed each parsed `GameStatus` and classifies the attempt: `Joined` once `State_Game` is
  reached, `Rejected` if an `ERR_` alert arrived first, `FailedWhileConnecting` if the game left `State_Connecting`
  without either, and `NeverConnected` if it never connected (a singleplayer or matchmaking launch). Reaching the game
  wins over a later error, so being kicked after playing still counts as a join; a fresh `State_Connecting` after
  playing resets the judgement so a failed reconnect is seen on its own.
- `GameStatusFeed` keeps a `JoinWatch` per watched game and, when the watch ends, logs one line: `"<server>: joined."`
  or `"<server>: the game closed while connecting, with no reason given."`. `Rejected` and `NeverConnected` add no
  line — a rejection already logged its reason, and a non-join launch has nothing to report. The server name is the
  one from the play session (its `SnowPlay`), captured while the session is still alive, falling back to the game's
  display name.
