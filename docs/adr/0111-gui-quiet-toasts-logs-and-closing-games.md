# Popups say what happened in plain words, with the game, map or friend; Snow's own chatter goes to the Logs page; Play turns into Stop

Status: Accepted

## Context
Every message any part of Snow reported became a popup at the bottom right, one replacing the other: "Language:
en_US.", "Presence: online (93 friends followed).", "Launched The Sims 4 from ...", LSX lines and so on. Most of them
are developer detail from the host and background work, the one worth reading was often replaced a second later, and
nothing could be read afterwards. A game Snow started could only be closed from inside the game or a task manager.
Three popup styles were mocked up (https://claude.ai/artifact/JytQf3YRRadAG5Pv8zM479); the user chose the mix
recommended there.

## Decision
- `GuiReporter` keeps every message (the last 5000) and offers `Background`, whose information lines only go to
  that log. The host, launches, joins without their own card and background lookups use it. Warnings from anywhere
  and answers to a click (download queued, signed in, request sent) still pop up.
- `ToastFeed` turns events into popups, at most three, the same text once, each with a close button, paused while
  the pointer is over it:
  - rich (a small coloured label, a picture, a timer bar; 7 s): a game starting (its cover), a server joined outside
    a join card (the map image when the server is in the cached list, else the cover), a friend starting a game
    (their avatar with "Join" when they can be joined);
  - plain (a tinted icon tile, title, line, optional button): confirmations (5 s), finished downloads with "Play"
    (7 s), warnings and failed downloads with "Downloads" (10 s).
- App notifications carry a subject (game id or friend pd). While Snow's window is active they show as popups only;
  otherwise also on the desktop, as before.
- Settings > Storage > Troubleshooting has "Debug tools" (`debug` in settings.json, off by default). On, the rail
  gets a Logs page: Snow's own messages (live, filterable to warnings) and each game's output file from `Snow/logs`
  (the last 400 kB), with Copy and Folder buttons.
- While a game runs, its Play button reads Stop, as in Steam. After a confirmation Snow asks every process under the
  game's folder to quit (Windows: WM_CLOSE to its windows; Wine: SIGTERM); still running after 20 s, Snow offers a
  forced close.
- A server's Join button on a game page reads "Joining ..." and can't be pressed until that join ends.

## Consequences
- Background problems reported only as information show nowhere but the Logs page.
- Under Wine, SIGTERM ends the game without letting it save, like ending it from a task manager.
