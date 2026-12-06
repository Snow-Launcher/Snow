# Game acquisition lives in Snow.Content, apart from Snow.Core

Status: Accepted

## Context
Snow's core (`Snow.Core`) is the launcher: EA sign-in, Battlelog, joining servers. Getting games onto disk is a
separate, much larger concern: ownership and catalog queries over EA's SAL gateway, content manifests, the ranged
ZIP downloader, installer (touchup) handling, PunkBuster and language filtering. Offline activation (OOA) and the
EA-app stand-in (LSX) are separate again.

## Decision
`Snow.Content` holds the acquisition pipeline: entitlements and ownership (SAL), the legacy catalog, the downloader,
and install/registration steps. It references `Snow.Core` only to reuse the signed-in account and its access tokens;
no authentication logic lives in `Snow.Content`. Offline activation lives in `Snow.Activation`, the EA-app stand-in
in `Snow.LocalServer`.

## Consequences
- The auth/Battlelog/join launcher does not carry the download pipeline's code.
- Token refresh is the caller's job: SAL clients are handed a valid access token and do not refresh it.

## Where
- `src/Snow.Content/Snow.Content.csproj`
