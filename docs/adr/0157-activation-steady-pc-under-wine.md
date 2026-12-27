# Snow keeps Wine's install date steady and warns when no monitor is active

Status: Accepted

## Context
A game with another machine hash (ADR 0032) needs another EA license, and EA limits how many PCs can use a game. Two
things change the hash under Wine without any change to the PC. Both were found on 2026-12-27 with Wine 11:
- `Win32_OperatingSystem.InstallDate` is the last-changed time of `drive_c`. In a throwaway prefix it followed a new
  folder in `C:\` and a time set by hand. OOA versions 0 to 2 hash it.
- With the lid closed and no other screen, X11 has no active monitor and Wine's `EnumDisplayDevices` lists no adapter.
  Battlefield 4 (v3) and Dragon Age: Inquisition (v2) then requested their own licenses for another hash. Turning the
  screen on with DPMS doesn't help. Versions 0 and 1 don't hash the GPU, and v4 games kept Snow's license.

## Decision
- `WineInstallDate.Keep` stores the time of `drive_c` in `snow-install-date` in the prefix the first time and puts it back
  whenever it differs: before a license check and before Snow reads the hardware. A new prefix starts with its own
  date, and a copied one keeps its hash.
- Before a v2 or v3 game starts, Snow warns if `ActiveMonitors.Count` is 0. It doesn't stop the start, since the game
  still works. Snow can't request the right license ahead, because what these games hash then is unknown.
- `ActiveMonitors` asks XRandR, which Wine uses too. sysfs isn't used, because some drivers may report connectors in use as
  disabled. If X11 or XRandR 1.5 is missing, the count is unknown and there is no warning. Checked on a laptop: 1 with the lid open, 0 with it closed.

## Consequences
- A date that changed before Snow stored it isn't recovered; the current one becomes the steady one.
- A program that uses the time of `drive_c` sees the old one.

## Where
- `src/Snow.Core/Platform/WineInstallDate.cs`, `src/Snow.Core/Platform/ActiveMonitors.cs`
- `src/Snow.App/ActivationService.cs` (`EnsureLicenseAsync`, `NoMonitorWarning`)
- `src/Snow.Activation/HardwareInfo.cs` (`GatherFromWine`)
