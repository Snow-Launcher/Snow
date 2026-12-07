# Server passwords are remembered

Status: Accepted

## Context
A password-protected server asked for its password on every join, in the app after each restart and on the website
every time. ADR 0088 kept typed passwords only in memory for the app's run.

## Decision
- The app saves each server password the player typed, or that came in a `snow://…?pw=` link, in
  `server-passwords.bin` in Snow's data folder (`%LocalAppData%\Snow`, `~/.local/share/Snow`), keyed by game and
  server GUID. On Windows the file is encrypted for the user with DPAPI (like the account tokens); on Linux only the
  user can read it (mode 0600).
- The password dialog still opens for a password server, filled with the saved password, so a changed or wrong one
  can be corrected; the corrected one replaces it.
- The website (servers page and join page) keeps the passwords typed there, or given in a join link's `#pw=`, in the
  browser's `localStorage` under `snow-server-passwords`, keyed the same way, and fills the password field with
  them. They never leave the browser except in the `snow://` link that starts the join.
- An unreadable file counts as no saved passwords; a failed save only keeps the password for the app's run.

## Consequences
- Server passwords sit on disk and in the browser. They are shared secrets of a game server, not account secrets.

## Where
- `src/Snow.Core/Battlelog/ServerPasswordStore.cs`
- `src/Snow.Gui/Services/ServerPasswords.cs`, `src/Snow.Gui/Services/SnowLinkHandler.cs`
- `website/js/sources.js` (`savedPassword`, `rememberPassword`), `website/js/join.js`, `website/js/servers.js`
