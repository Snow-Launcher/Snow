# Accounts are stored one file each, encrypted with DPAPI on Windows and owner-only elsewhere, written atomically

Status: Accepted

## Context
Snow keeps several signed-in EA accounts and needs one active account. Tokens are secrets. A crash mid-write must not
leave a torn account file. The project was formerly called BF3Launcher and stored its data in
`%LocalAppData%\BF3Launcher`, with a single `tokens.bin`. The same EA account must not be added twice; the EA persona
id is the stable identity for that.

## Decision
- Each account is `<LocalAppData>/Snow/accounts/<slot>.acct` (slots "1", "2", ...); the active slot id is in
  `accounts/active.txt`. If that pointer is missing or stale, the first account on disk is active.
- On Windows the JSON is encrypted with DPAPI (`CurrentUser`). Elsewhere it is plain JSON in a file created with mode
  0600 from the start (`UnixFileMode` on create), so it is never readable by others, not even briefly. A leftover
  temp file keeps its old mode, so the mode is set again on the open handle before any content is written.
- Writes go to `<file>.tmp` and are then moved over the old file.
- One-time migrations: the `BF3Launcher` folder is renamed to `Snow`, and a legacy `tokens.bin` is imported as account
  "1" when no accounts exist.
- Duplicate sign-ins are detected by persona id.
- Nothing that fails to read is mistaken for "never signed in": an account file that cannot be read or decrypted is
  listed with its error (`AccountSummary.ReadError`), and a failed migration is kept in `AccountStore.Problems` with
  the old data left in place.

## Consequences
- Off Windows the tokens' only protection is the file mode (no OS keyring).

## Where
- `src/Snow.Core/Auth/AccountStore.cs` (`AccountStore`)
- `src/Snow.Core/Auth/StoredAccount.cs` (`StoredAccount`)
