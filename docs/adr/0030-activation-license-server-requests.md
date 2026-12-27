# Licenses and GameTokens are requested live from EA's OOA license endpoint

Status: Accepted

## Context
EA's OOA license server is `GET https://proxy.novafusion.ea.com/licenses` with the query parameters
`contentId`, `machineHash`, `nonce` (random hex) and `ea_eadmtoken` (the user's access token). The client
identifies itself with `X-Requester-Id: Origin Online Activation` and `User-Agent: EACTransaction`. The
response body is the AES-CBC encrypted license XML (without the 65-byte signature region, which only
exists in the on-disk `.dlf`) and the signature is in the `x-signature` header.

Games that do activation over LSX (`RequestLicense`, e.g. Denuvo titles) need a license that carries a
`GameToken`. The same endpoint issues it when two more parameters are sent: `requestToken` (the game's
`RequestTicket`) and `requestType` (its `TicketEngine`).

## Decision
- `LicenseClient.RequestLicenseAsync` returns the `x-signature` and the raw body for `LicenseStore.Write`.
- `LicenseClient.RequestGameTokenAsync` decrypts the body and returns its `<GameToken>` (empty if none).
- No per-game license blob is frozen into Snow: every license is fetched for the current machine and user.
- The access token travels in the query string, as EA requires, so request URLs must never be logged.
- When the server refuses, the error names the HTTP status and the server's answer (`DescribeRefusal`), because the
  status alone doesn't say why (NFS Unbound got a bare 403, 2026-12-27). The access token, the game's ticket and any run
  of 40 or more token characters are cut out first, unreadable answers are left out, and the text ends after 300
  characters.

- Before a game starts (plain start, server join, campaign), Snow checks its license if the game uses OOA v0 to v3:
  it computes this machine's hash and compares it with the license's. For v0 (BF3) the hash includes the OS install date
  and OS serial, which under Wine belong to the prefix, so a new or moved prefix makes the license stale and the
  game shows "Could Not Activate" (BF3, 2026-12-05). BF4's and Hardline's v3 licenses from the old prefix still
  matched in the new one, so v3 only goes stale with real hardware changes. For v4 only
  licenses Snow requested itself are checked (ADR 0065), so a game's own working license is never replaced. The check is `ActivationService.EnsureLicenseAsync`: the normal activation without
  `--force`, quiet when the license fits, which restores a matching backup or requests a new license from EA. A
  passed check is remembered per license file and prefix (`LicenseChecks`, `license-checks.json`), so reading the
  hardware (about 5 s under umu) happens again only when either changes. A real hardware change with the same prefix
  and license isn't noticed until `snow activate` runs.
- Licenses are only ever written as EA's server issues them; Snow never edits or re-signs one. Offline, a stale
  license can only be replaced by a backup that fits; otherwise Snow says that renewing needs a connection.

## Consequences
- Activation needs network access and a valid EA session.
- Any logging added around these calls must redact the URL.

## Where
- `src/Snow.App/ActivationService.cs` (`EnsureLicenseAsync`), `src/Snow.App/LicenseChecks.cs`
- `src/Snow.Activation/LicenseClient.cs` (`RequestLicenseAsync`, `RequestGameTokenAsync`)
- `src/Snow.LocalServer/Lsx/LsxAccount.cs` (`GetLicenseAsync`)
