# Joining a server follows Battlelog's own launcher flow, driven from the EA login

Status: Accepted

## Context
Battlelog's web launcher joins a server by: reading the server's `gameId`, reserving a slot, fetching a launch token,
then starting the game with `-requestState State_ClaimReservation` and an XML parameter element. The flow is the same
for BF3, BF4 and Hardline; the section (`bf3`/`bf4`/`bfh`) picks the endpoints. Facts observed live:
- `hasPassword` and other flags come as 0/1 numbers, sometimes strings, not booleans.
- A reservation Battlelog still holds from an earlier attempt blocks a new one (`ALREADY_GAME_MEMBER`,
  `RESERVATION_ALREADY_EXIST`, `ALREADY_IN_QUEUE`) even when the game is not running.
- The launch token's auth code is short-lived: one fetched before minutes in a queue has expired, and the game starts
  then quits.
- The queue is polled every 10 s; between updates Battlelog answers `NO_MATCH` or `NOT_FOUND`, which mean "nothing
  new", not the end. `JOINING` means it is our turn. The reservation's `slot` is the initial queue position; the
  server's queue length is `slots["1"].current` on its show page.
- Battlelog sometimes answers a request it serves fine a moment later with 422 or 5xx.
- The token endpoint answers JSONP (`name( {...} )`).
- Battlelog's launcher (`launcher._claimReservation`) passes `isspectator=true` instead of the spectator role,
  `putinsquad=true`, and on a friend join the friend's `invitepersonaid`/`invitepersonaname` from the reservation.
- Game types in `launcher/settings` `commandLine`: "1" multiplayer, "2" campaign, "4" co-op. Co-op wants the unlocked
  missions string (`COOP_006:HARD,EASY;...`).
- `launcher/settings` sometimes comes back without `commandLine` (seen right after a cloud-save sync). The join reads
  it once more after 1.5 s and otherwise ends with a message instead of a crash (`JoinService.CommandLine`).

## Decision
- Verify a given password first (`launcher/verifypassword`) so a wrong one fails clearly instead of the game closing.
- Reserve with `launcher/reserveslotbygameid/1/{persona}/{gameId}/{role}/{guid}/{friendPersonaId|0}`. If a stale
  reservation blocks it and the game is not running, leave (`mpleavegameserver`), wait 2 s, and try once more.
- When queued, poll `fetchQueueStatus` every 10 s, report the position only when it changes, read the queue length
  every other round, give up after 3 minutes without a position or 30 minutes in all, and leave the queue on cancel.
- Fetch the launch token only right before starting the game.
- Retry GETs on 422, 429 and 5xx up to three times (1 s, then 2 s apart); accept JSON or JSONP.

## Consequences
- Tied to Battlelog's endpoint shapes and error codes.

## Where
- `src/Snow.Core/Battlelog/JoinService.cs` (`JoinService`)
