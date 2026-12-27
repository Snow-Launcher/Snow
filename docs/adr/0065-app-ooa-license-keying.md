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
- A PC can have more than one hash. Under Linux a session loses access to `/dev/dri/renderD*` while a lock screen with its
  own session (lightdm's) is in front; Wine then lists only Mesa's software renderer, and v3 games hash that. On
  2026-12-27 nine games were re-keyed this way, and EA then refused NFS Payback because "too many computers" had used
  it. So Snow stores every license it sees as `%LocalAppData%/Snow/licenses/{contentId}.{hash}.dlf` (0600) and installs
  the one for the current hash instead of requesting it again. Only without one does it ask EA, blocked card or not. Verified
  2026-12-27 with Battlefield 1, also behind the real lock screen, and Squadrons (both v3): they accept the swapped
  license and leave it alone.
- EA gives some licenses, mostly those of EA Play games, an `EndTime` about 37 days after the grant. An expired license is
  not put back, and the one in place is requested again unless it carries a GameToken, which only the game can renew. For
  one hash the license granted last is stored.
- If the game's `.dlf` is missing, nothing is stored or put back: a game deletes a license it rejects. The
  exception stays the license with a GameToken (ADR 0033).
- `LicenseChecks` skips the hash when a license passed before; its key names the blocked cards, so locking or unlocking
  the screen checks again.
- Uninstalling a game keeps its license, so a reinstall needs no activation.

## Consequences
Games that self-activated keep working; Snow does not overwrite better licenses. A wrong computed hash on newer OOA
versions only matters when no earlier license exists.

## Where
- `src/Snow.App/ActivationService.cs` (`ActivationService.ActivateAsync`, `EnsureLicenseAsync`)
- `src/Snow.Activation/LicenseStore.cs` (`OoaLicense.IsWrongSnowLicense`, `KeepIssued`, `RestoreIssued`)
- `src/Snow.Activation/GraphicsAccess.cs` (`BlockedCards`), `src/Snow.App/LicenseChecks.cs` (`Key`)
- `src/Snow.App/LsxAccountFactory.cs` (`LsxAccountFactory.LicenseFetcher`)
- `src/Snow.App/GameUninstall.cs` (`GameUninstall`)
