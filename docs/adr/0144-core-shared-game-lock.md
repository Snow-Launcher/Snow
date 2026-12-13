# A game isn't started while another holds the lock they share

Status: Accepted

## Context
Battlefield 3, Hardline, Battlefield 2042 and Battlefront II all name the mutex
`Global\{5C009BF0-B353-4fc3-A37D-CC14511238AC}_Instance_Mutex` in their programs, and Venice Unleashed runs Battlefield
3's. If it exists when Hardline starts, the game ends within seconds without a message or a crash report: it did so while
Venice Unleashed was open, and also while only a script held the mutex (2026-12-13). With only a Venice Unleashed server
running, Hardline started. Snow said "Launched" each time. The other games weren't tried, but carry the same name.

The name isn't found in `bf4.exe` or `bfv.exe`; whether they use the lock isn't known.

## Decision
- Before a start on Windows, Snow checks if the mutex exists, and then if the game's program contains its name. Only with
  both does it refuse the start and name the game to close. The program is read only when the mutex exists.
- The game's own running copy doesn't count: a server switch closes it and starts it again.
- The mutex doesn't tell who holds it. Snow names the first known game that runs, Venice Unleashed last, because its
  server can run without holding the lock.
- Starting Venice Unleashed isn't checked: how it reacts to the lock wasn't tested.

## Where
- `src/Snow.Core/Platform/SharedGameLock.cs`
- `src/Snow.App/Launch/OtherGameOpen.cs`
