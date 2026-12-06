# Running games are found through /proc, considering only Wine processes

Status: Accepted

## Context
Under Wine a game's host process is named after the exe (`bf3.exe`, cut to 15 characters) and its `argv[0]` is the
Windows image path, so `Process.GetProcessesByName` cannot see it. A native process may share a game's name. A
process started by a bare name (The Sims 4's launcher starts `TS4_x64.exe` that way) has no folder in `argv[0]`; its
working directory is then the exe's folder. `Path.GetFileName` on Linux does not split on `\`.

## Decision
On Linux, read `/proc/<pid>/cmdline` and consider only processes whose `argv[0]` ends in `.exe`; map the image path to
the host with the prefix's drive mapping, or use `/proc/<pid>/cwd` for bare names. On Windows use the process API.

## Where
- `src/Snow.Core/Platform/GameProcesses.cs` (`GameProcesses`)
