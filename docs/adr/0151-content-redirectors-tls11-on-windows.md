# EA's redirectors use TLS 1.1 on Windows

Status: Accepted

## Context
Snow finds BF1's and BFV's Blaze servers through `gosca.ea.com:44125` (ADR 0146) and BF3's, BF4's and Hardline's
through `gosredirector.ea.com:42127` (ADR 0149, 0150). Both redirectors send certificates MD5-signed by EA's own
authorities, and Snow checks them itself.

On Windows, SChannel aborts the TLS 1.2 handshake with both of them ("the token supplied to the function is invalid",
SEC_E_INVALID_TOKEN) before Snow's certificate check runs. TLS 1.0 and 1.1 work. The redirectors answer
TLS 1.2 first, so offering 1.1 next to 1.2 doesn't help: Windows doesn't fall back by itself. On Linux, TLS 1.2 works.

## Decision
- `TlsBlazeStream.Md5SignedProtocols` is TLS 1.0 and 1.1 on Windows and TLS 1.2 elsewhere.
- Both redirector lookups use it: the HTTP client of `BlazeRedirector.LookUpAsync` and the Fire1 connection of
  `BlazeRedirector.Fire1LookUpAsync`.
- The Blaze servers themselves keep TLS 1.2; their certificates are SHA-1 or SHA-256 signed and work on Windows.

## Consequences
- A redirector answer only names a host and port; Snow pins the certificate (`gosca`) or checks it against the carried
  OTG3 key, so the older protocol doesn't let anyone else answer.
- If an administrator turned TLS 1.0 and 1.1 off in Windows' SChannel settings, the lookups fail again and the
  server lists show only bflist.io's servers; BF1 and BFV show no servers or players.

## Where
- `src/Snow.Content/Servers/BlazeChannel.cs` (`TlsBlazeStream.Md5SignedProtocols`, `TlsBlazeStream.OpenAsync`),
  `src/Snow.Content/Servers/BlazeRedirector.cs`
