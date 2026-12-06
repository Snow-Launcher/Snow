# Sign-in goes through EA's web page and a qrc:// link handed back to Snow

Status: Accepted

## Context
EA's sign-in page, as used by the EA app, ends by sending the browser to a `qrc://` link. The OS hands that link to
whichever program is registered for the scheme.

## Decision
- Snow registers itself for `qrc://` at sign-in time (CLI or app), opens EA's page, and waits up to 10 minutes on a
  loopback listener; the second Snow process started by the OS passes the link on to it.
- After sign-in, the Battlelog persona name and id label the account. An account with the same persona keeps its slot
  and gets the new sign-in; otherwise it goes into the given or next free slot.

## Consequences
No password is typed into Snow. Sign-in depends on the desktop's URL-scheme handling.

## Where
- `src/Snow.App/AccountSignIn.cs` (`AccountSignIn`)
