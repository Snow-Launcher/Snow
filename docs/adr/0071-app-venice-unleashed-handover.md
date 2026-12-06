# Joining a VU server hands the link to the running VU the way VU's website does

Status: Accepted

## Context
Venice Unleashed runs on the BF3 install. A running VU accepts a join link (`vu://join/<server id>[/<password>]` or
`spectate`) when a second `vu.exe` is started with it, the same way VU's website does. VU handles a link only from its
menu: on a server, a link just makes it leave. Once back in its menu VU logs nothing, and a link sent while it is still
tearing the level down is lost. Under Wine the `vu` process appears only after the runner has started up. VU needs LSX
only to link VU to the EA account the first time.

## Decision
- A join while VU is not running starts Snow's own VU launch (right game path and Wine setup) with the join request as
  its argument.
- A join while VU is running and on a server: the link is sent, Snow waits (up to 30 s) for VU to print that it unloads
  its `vu` module, waits for the console to be quiet (3 s, at most 20 s) plus 3 more seconds, then sends the link again
  (twice at most, 15 s each) until VU says it is joining.
- LSX for VU is opt-in (`UseLsx`). A standalone LSX run waits 15 seconds for the process to appear, then polls every 2
  seconds until VU exits.
- Inside the host, VU's console is followed to know its server, and VU reports as itself on BF3's offer (what EA's
  presence knows).

## Consequences
Switching VU servers from Snow works without the user leaving the server first. The timings are empirical; see the
issue drafts.

## Where
- `src/Snow.App/Launch/VuLauncher.cs` (`VuLauncher.HandOverAsync`, `VuLauncher.LaunchAsync`)
