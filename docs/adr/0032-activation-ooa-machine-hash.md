# The OOA machine hash is reproduced exactly, per OOA version, from the game's own view of the machine

Status: Accepted

## Context
OOA binds a license to a machine through a `MachineHash`: SHA-1 over a `;`-joined string of hardware
fields. The field set and formatting depend on the OOA version, which follows the product version of the
game's `Core\activation.dll` (or `Core\awc.dll`):

| Product version | OOA version | Fields after board manufacturer + serial |
|---|---|---|
| < 4 | 0 | hostname, BIOS manufacturer, BIOS serial, OS install date, OS serial |
| 4.0 - 4.6, or no DLL found | 1 | same as 0 |
| 4.7.0 - 4.7.5 | 2 | BIOS man., BIOS serial, OS install date, OS serial, C: volume serial, GPU, CPU vendor, EDX, ECX, CPU brand |
| 4.7.6 - 4.x (activation 4.8-4.11: BFH, BF4) | 3 | BIOS man., BIOS serial, C: volume serial, GPU, CPU vendor, EDX, ECX, CPU brand |
| >= 5 | 4 | BIOS man., BIOS serial, C: volume serial, GPU, CPU vendor, EDX+EAX (upper hex), CPU brand |

Battlefield 3 is version 0, Need for Speed Rivals version 1. Facts the code must reproduce:
- Versions below 4 format each digest byte with `%x` (no leading zero). This is an EA bug that must be
  copied; version 4 uses zero-padded hex.
- The CPU brand comes from CPUID leaves 0x80000002..0x80000004, cut at the first NUL and then padded with
  NULs to exactly 47 bytes. Versions 2, 3 and 4 hash the brand only up to its first NUL. Verified under Wine against
  the license Dragon Age: Inquisition requested itself (v2), BF4 and BFH licenses (v3) and the licenses 19 v4 games
  requested themselves (2026-12-27).
- The CPU vendor is CPUID leaf 0's EBX, EDX, ECX (12 bytes, e.g. `GenuineIntel`).
- The GPU is a `PNPDeviceID` trimmed at its last backslash (the instance path is dropped), but only when
  there is an instance part: Windows gives `PCI\VEN_..\<instance>`, newer Wine just `PCI\VEN_..`, and
  cutting that at its only backslash would leave `PCI`.
- A machine can have several video controllers (e.g. a USB or virtual display next to the real GPU); EA
  hashes one specific controller.
- Under Wine, the game hashes Wine's view of the machine: Wine's WMI/SMBIOS values, its OS serial and
  install date, the prefix's C: volume serial and the Wine computer name. CPUID is passed through by Wine.
  Wine also lists Mesa's llvmpipe software renderer (Vulkan vendor 0x10005, shown as `VEN_0005`),
  and lists it before the real GPU. v3 games hash the real GPU; v4 games hash the first controller listed, so the
  software renderer. If Wine lists only `VEN_0005`, v3 games hash that.
- Wine reports the last-changed time of the prefix's `drive_c` as the install date (Wine 11), so adding or removing
  something directly in `C:\` changes the hash of versions 0 to 2. Snow puts that time back (ADR 0157).
- Without an active monitor (a laptop with its lid closed and no other screen), Wine lists no display adapter to the
  game, although `wmic` still lists the GPU. BF4 (v3) and Dragon Age: Inquisition (v2) then hash something else, not
  known yet, and replace Snow's license with their own. Snow warns before it starts them (ADR 0157).
- A v4 game that finds a license for another hash requests its own. PvZ Garden Warfare (activation 5.2.21) can't: it
  deletes the license and shows EA's sign-in window. With the right hash it keeps Snow's license.
- Off Windows, .NET's `FileVersionInfo` only reads managed assemblies; a native DLL reports 0.0.0, which
  would make every game OOA version 0. The version must be read from the PE's `VS_FIXEDFILEINFO`
  directly: it starts with the signature `0xFEEF04BD`, followed by struct version, file version MS/LS,
  then product version MS/LS (major = MS >> 16, minor = MS & 0xFFFF, build = LS >> 16).

## Decision
- `HardwareInfo.Gather` reads WMI on Windows; under Wine it asks the prefix (`wine wmic`,
  `Wine.VolumeSerialC`) for exactly the values the game will see, and reads CPUID natively.
- `GpuCandidates` keeps the order the system lists. `GpuPnpId`, used up to v3, prefers a controller other than
  `VEN_0005`; v4 takes the first candidate.
- `BuildHashString` implements the table above; `Hash` applies the `%x`/`%02x` rule. Both are
  deterministic: the raw hostname, the install date exactly as WMI gives it, the first GPU candidate and
  `%02x` only from version 4. This is the recipe verified under Wine 11 against BF3 (v0), BF4 and BFH (v3) licenses,
  and the licenses Rivals (v1), Inquisition (v2) and 19 v4 games requested themselves (2026-12-27); Windows is
  not yet confirmed against real licenses.
- A field WMI, `wmic` or the volume query cannot supply keeps EA's placeholder (`Microsoft Corporation`,
  `None`, `00000000`) and is recorded in `HardwareInfo.Fallbacks` with the reason (only
  `ManagementException`, `COMException` and `UnauthorizedAccessException` are caught).
  `UnknownHashedFields(version)` lists the ones that version hashes, so activation can warn that the
  license will probably be rejected.
- Variant hashing (hostname case, a CIM-normalised date, GPU id forms, hex padding) lives only in
  `MachineHashSweep`, a diagnostic for `snow activate --verify`; production code never picks a variant.
  `CimDateTime` parses and formats real CIM `DATETIME` strings (`yyyyMMddHHmmss.ffffff±UUU`).
- `LicenseClient.DetectVersion` falls back to `ReadPeProductVersion` when `FileVersionInfo` reports 0.0.0.
- SHA-1 is used only because EA's hash is SHA-1 (CA5350 is suppressed with that justification); it has no
  security role in Snow.

## Consequences
- Any difference in one field (hostname case, date format, GPU id form) yields a different hash and a
  license the game rejects. `MachineHashSweep` (`HostnameAndDateVariants`, `GpuVariants`, `All`)
  compares against a known-good `MachineHash` when a new machine or game disagrees; a match there is a
  finding to encode in `BuildHashString`, not something production applies.
- New OOA versions need a new row in `BuildHashString`.

## Where
- `src/Snow.Activation/HardwareInfo.cs` (`Gather`, `GatherFromWine`, `Hash`, `BuildHashString`, `Fallbacks`, `UnknownHashedFields`, `TrimPnp`, `ReadCpu`)
- `src/Snow.Activation/MachineHashSweep.cs`, `src/Snow.Activation/CimDateTime.cs`
- `src/Snow.Activation/LicenseClient.cs` (`DetectVersion`, `ReadPeProductVersion`)
