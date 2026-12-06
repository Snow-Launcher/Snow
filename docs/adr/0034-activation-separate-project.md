# Offline activation is its own project, separate from downloading and installing

Status: Accepted

## Context
Offline activation (OOA) fetches and stores the per-machine game license (`.dlf`) and computes the
hardware fingerprint it is bound to. A consumer may need to license a game that is already on disk.

## Decision
`Snow.Activation` holds only activation (license client, license store, OOA cipher, hardware info) and
depends only on `Snow.Core`. It does not reference the downloader or installer. WMI
(`System.Management`) is used for the hardware fingerprint on Windows only; calls are guarded at runtime.

## Consequences
A game already on disk can be licensed without pulling in the download pipeline.

## Where
- `src/Snow.Activation/Snow.Activation.csproj`
