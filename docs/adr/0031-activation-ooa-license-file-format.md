# OOA licenses are stored as EA's .dlf files, byte for byte as the server sent them

Status: Accepted

## Context
Origin Online Activation (OOA) games look for their license at
`%ProgramData%\Electronic Arts\EA Services\License\{contentId}.dlf`. On Linux the game runs inside a Wine
prefix, so the file it reads is the prefix's `drive_c/ProgramData/...`, not anything on the host.

A `.dlf` is a 65-byte signature region followed by the encrypted license XML. The cipher is AES-128-CBC
with a fixed key and an all-zero IV, PKCS7 padding. The key is EA's (reverse-engineered), not a secret of
Snow's. EA's license server returns the license XML encrypted the same way, and signs it; the signature
comes back in the `x-signature` response header.

How the signature is stored depends on the game's OOA state, which is read from the install:
- no `Core\` folder: OOA is disabled, no license is needed;
- `Core\activation.exe` present (e.g. Battlefield 3): the signature is stored as the raw server string;
- otherwise: the signature is base64-decoded before it is stored.

EA also keeps a cached copy of each license as `{contentId}_cached.dlf` next to the primary file.

## Decision
- `LicenseStore.LicenseDir` resolves to the Wine prefix's ProgramData when Wine is needed, else
  `CommonApplicationData`.
- `LicenseStore.Write` writes the signature (raw or decoded, per `OoaState`), truncated or zero-padded to
  exactly 65 bytes, followed by the encrypted body **verbatim** from the server. The body is never
  re-encrypted, so it stays exactly the bytes the server signed.
- Both `{contentId}.dlf` and `{contentId}_cached.dlf` are written.
- Before the first overwrite, any existing license (primary and cached) is copied to `.bak` once, and never
  overwritten by later runs, so the original can always be restored (`snow` activation restore,
  `LicenseStore.Restore`).
- Parsing is by XML local element name (`MachineHash`, `ContentId`, `UserId`, `StartTime`, `GrantTime`,
  `GameToken`), so namespaces in EA's XML do not matter.

The OOA `Core` folder is looked up in the install root first, then up to three folders deep for a `Core` folder holding `activation.dll`, `awc.dll` or `activation.exe`: older games keep it beside their exe (Mass Effect 3: `Binaries\Win32\Core`), and missing it made Snow treat them as not activated.

## Consequences
- The fixed key and IV are hard-coded in `OoaCrypto`; if EA changes the cipher, every license breaks.
- Keeping the server's ciphertext untouched avoids any signature mismatch from re-encryption.
- The `.bak` files persist forever next to the license; they hold the pristine original, not the latest.

## Where
- `src/Snow.Activation/LicenseStore.cs` (`LicenseStore.LicenseDir`, `Write`, `BackupOnce`, `Restore`, `Parse`)
- `src/Snow.Activation/OoaCrypto.cs` (`OoaCrypto`, `SignatureRegion`)
- `src/Snow.Activation/LicenseClient.cs` (`OoaState`, `LicenseClient.DetectState`)
