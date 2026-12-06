# The pc_sign device signature is built locally from hardware ids and HMAC-signed with EA's keys

Status: Accepted

## Context
EA's authorize endpoint expects a device signature, `pc_sign`. Its format is
`base64url(json-payload).base64url(HMAC-SHA256(key, payload))`. The payload carries hardware identifiers, and its
`sv` field (`v1` or `v2`) selects which of two signing keys was used. Both keys are reverse-engineered constants, not
secrets Snow owns. EA recomputes the HMAC over whatever payload it receives, so only self-consistency matters, not the
order of the fields or whether the hardware values are real. A missing `mac` is accepted.

## Decision
- On Windows the identifiers come from WMI (`Win32_BaseBoard`, `Win32_BIOS`, `Win32_OperatingSystem`,
  `Win32_DiskDrive` index 0, `Win32_VideoController`'s PNP device id) and the first non-loopback NIC's MAC, written as
  `$` + lowercase hex. This is why the project references `System.Management` (used only on Windows, guarded at
  runtime).
- Elsewhere, or when WMI fails, fixed defaults are used ("Microsoft Corporation", "None", install date
  `1970-01-0100:00:00.000000000+0000`); the result is still a structurally valid signature. Only WMI and network
  errors fall back; each fallback is listed in `PcSignProvider.HardwareFallbacks` and shown at sign-in.
- The hardware identifiers are read once per process and reused, so `mid` stays the same across signatures.
- `mid` is the FNV-1a 64-bit hash of board/BIOS/OS values plus the MAC. `sv` is picked at random per signature.
- Payload keys are written in the reference implementation's order (`av, bsn, gid, hsn, mac, mid, msn, sv, ts`),
  though EA does not require it.

## Consequences
- Linux sign-ins all present the same default hardware identity.
- If EA ever validates the hardware values or rotates the keys, sign-in breaks until the constants are updated.

## Where
- `src/Snow.Core/Auth/PcSignProvider.cs` (`PcSignProvider.Create`)
- `src/Snow.Core/Snow.Core.csproj` (`System.Management` reference)
