# 0127 — Venice Unleashed is followed as VU, never as BF3, and its server comes from bflist.io

## Status

Accepted.

## Context

Snow adopts games it didn't start by looking for programs running from an install folder. Venice Unleashed runs
`vu.exe` from `%LocalAppData%\VeniceUnleashed\client`, but it also starts BF3's own `Core\EACoreServer.exe`. Snow then
adopted BF3: the account showed "Playing Battlefield 3", and Snow ran BF3's Battlelog state tracking and server search,
which fail for VU. VU started by Snow also borrowed BF3's profile including its state pipe, so the state feed watched
BF3's pipe for VU. VU has no state pipe and doesn't report its server to Snow; only bflist.io lists who is on which
VU server.

## Decision

- While VU runs, BF3's install folder doesn't count as BF3. If no VU session exists yet, Snow follows VU instead
  (`VuLauncher.ProfileFor`), with no state pipe and no Battlelog tag, so no state steps run.
- For every VU session, Snow asks bflist.io which VU server lists the player (EA name, then Battlelog soldier name),
  20 seconds after the start and then once a minute, and shows that server. It clears the server only if it was the
  one that reported it, so a server found from VU's console output (when Snow started VU and reads it) isn't undone
  by a name bflist.io doesn't know.

- Programs in a game's `Core\` folder (EA's `EACoreServer.exe`) don't count as the game running, like its
  `__Installer\` folder (`GameLauncher.IsGameImage`). The helper can outlive VU, and Snow then kept BF3 "running".
- The Play menu's Campaign and Co-op say why they don't start (game seen running, a download, busy) instead of doing
  nothing.

- In the app VU belongs to BF3: BF3's tile reads "Playing VU", its page shows "Playing Venice Unleashed on <server>",
  the main button is Stop (closing the programs in VU's client folder), and the Play menu is hidden while it runs, so
  no second BF3 starts on the same files. Friends still see "Venice Unleashed".

## Consequences

- If the VU account's name differs from the EA and soldier names, Snow shows VU without a server.
- A server change shows up to a minute late.
