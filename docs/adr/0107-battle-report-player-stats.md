# 0107 — Battle reports show your stats, a headshot estimate and averages

## Status

Accepted.

## Context

The general battle report (0106) has every player's kills, deaths, assists,
accuracy, kill streak and score, but not shots fired, ribbons or weapons.
Battlelog has a second report for one player of one round:
`/{game}/battlereport/loadplayerreport/{reportId}/1/{personaId}/`, with the
same sign-in as the general report. In BF3 its `playerReport.intData` holds
this round's counters as strings (`c___k_g` kills, `c___d_g` deaths,
`c___ka_g` assists, `c___sfw_g` shots fired, `c___shw_g` shots hit, `rNN_00`
ribbons earned; keys ending in `_a` are career totals), plus `topWeapon` and
`unlocks.awards`. BF4's has `stats` (kills, deaths, shots, vehicles
destroyed, assists), `unlocks.awards` and `best`; BF4's general report
already carries the same object as `playerReport`. No report has headshots.

## Decision

Snow fetches the player report for your own soldier only, when it reads a
report you are on the scoreboard of, and stores it raw as `player` next to
`details` in the archive. BF4 and Hardline reports that already embed it
aren't fetched twice. A broken answer isn't stored and isn't asked again
until Snow restarts. The background archiving fetches missing player reports
in the same queue, one request a second.

Headshots are estimated from the repeatable headshot ribbon: BF3's Accuracy
Ribbon (`r11`) is 5 headshots, BF4's Headshot Ribbon and Hardline's Headshot
Coin (`r04`) are 3. n ribbons mean between n×per and n×per+per−1 headshots,
so Snow shows the lower bound as "≥" and says it's an estimate. BF3 reads the
round's `r11_00`; BF4 and Hardline count `r04` awards' `timesTaken`. The BF4
and Hardline award format is unverified (no sample with kills yet).

Game-specific: shots, ribbons and the top weapon need the player report;
vehicles destroyed come from BF4's; heals and revives aren't recorded by BF3.
Anything a game doesn't record is unknown, not zero. Score is the combat
score, as on the scoreboard.

The reports screen's summary (last 10, last 25 or all games of the current
filters) and `snow reports --stats`'s averages are computed only from the
archive, off the UI thread, and never fetch anything. Rounds without saved
stats are left out and the summary says how many counted.
