# OOA licenses are keyed to this machine and an existing valid license is kept

Status: Accepted

## Context
EA's OOA license service issues a license keyed to the machine's hardware hash. For OOA versions 0 and 1 (BF3) Snow
computes the hash exactly. For higher versions the computed hash may differ from what the game computes on some
machines. A hardware change, or a Wine upgrade that reports new values (for example Wine 11's board serial), changes the
hash. A license the game activated itself carries a GameToken that Snow's own request cannot get, and some games (BFH)
delete a license without a GameToken when they need it, falling back to their login window.

## Decision
- For OOA v0/v1 the computed hash always wins, so a hardware or Wine change re-keys the license.
- For higher versions, the hash of an existing license (ground truth from a prior activation on this machine) is reused
  instead of the computed guess.
- A license that is already valid for this machine is kept rather than replaced (unless forced).
- Exception for v4: until 2026-12-27 Snow requested v4 licenses with a wrong hash (ADR 0032), so an existing hash is no
  proof there. A v4 license that Snow requested, without a GameToken and with a hash other than the computed one, is
  renewed before the game starts, on install and by `snow activate`. The server puts the `Nonce` Snow sends into the
  license; the 19 licenses v4 games had requested themselves carry none, so those are never touched. v3 games' own
  licenses do carry one, so the rule doesn't apply to them. If the renewal fails, the old license stays.
- When a game asks over LSX (`RequestLicense`), the license is fetched live from EA's OOA service with the content id
  the game announced, the machine hash for its OOA version (detected from the install) and the game's ticket. On
  failure the game gets an empty license and the reporter says why; Snow never makes up a token.
- Uninstalling a game keeps its license, so a reinstall needs no activation.

## Consequences
Games that self-activated keep working; Snow does not overwrite better licenses. A wrong computed hash on newer OOA
versions only matters when no earlier license exists.

## Where
- `src/Snow.App/ActivationService.cs` (`ActivationService.ActivateAsync`, `EnsureLicenseAsync`)
- `src/Snow.Activation/LicenseStore.cs` (`OoaLicense.IsWrongSnowLicense`)
- `src/Snow.App/LsxAccountFactory.cs` (`LsxAccountFactory.LicenseFetcher`)
- `src/Snow.App/GameUninstall.cs` (`GameUninstall`)
