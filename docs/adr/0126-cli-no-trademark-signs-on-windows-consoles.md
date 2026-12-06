# 0126 — The CLI leaves out ™ and ® where the Windows console can't print them

## Status

Accepted.

## Context

EA's game names carry ™ and ® ("Battlefield™ 3"). A Windows console on its usual code page prints them as "T" and
"R", so `snow games`, `snow punkbuster` and every other command showed "Battlefield 3T Limited Edition". Switching
the console to UTF-8 would change how all of Snow's output is encoded, also when it's piped into other programs.

## Decision

On Windows, when the console's output code page isn't UTF-8, the CLI wraps standard output and error in a writer that
drops ™ and ® (`src/Snow.Cli/PlainConsole.cs`, set up first in `Program.cs`). The names then read as they do in the
app's library. Other characters and other systems are left alone.
