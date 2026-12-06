# Licenses with a GameToken are remembered outside the Wine prefix and reused

Status: Accepted

## Context
Some titles (Battlefield Hardline) require a license that carries a `GameToken`. Only the game's own
activation can obtain one, because its DRM supplies the ticket the token is issued for; Snow's own
license request does not produce it. The GameToken is bound to the machine, not to the Wine prefix.

## Decision
- After the game has activated itself, `LicenseStore.RememberGameToken` copies the license (only if it
  carries a GameToken) to `%LocalAppData%/Snow/licenses/{contentId}.dlf`, readable by the user only (0600).
  It returns a `GameTokenBackup`: `IsSaved`, or a `Failure` naming the folder and the IO error, which
  callers show the user as a warning.
- `LicenseStore.RestoreRemembered` installs that copy (primary and `_cached`) into a prefix when its
  `MachineHash` matches the machine's hash.

## Consequences
- One login in the game's activation window covers every prefix on the machine and survives a prefix
  being recreated.
- If the copy cannot be written, the user is told why and has to log in through the game's activation
  again later.

## Where
- `src/Snow.Activation/LicenseStore.cs` (`OoaLicense.HasGameToken`, `RememberedPath`, `RememberGameToken`, `RestoreRemembered`)
