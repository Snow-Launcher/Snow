# Sign-in uses EA's JUNO desktop client with a qrc: redirect bridged to a loopback listener

Status: Accepted

## Context
EA's sign-in only works for registered OAuth clients. The public EA desktop client is `JUNO_PC_CLIENT`; its client
secret is a reverse-engineered constant the EA app ships with, not a secret Snow owns, and EA requires it on the
token exchange. The redirect URI registered for that client is the custom scheme `qrc:///html/login_successful.html`,
and the token exchange must send that same value. A normal browser cannot deliver a `qrc:` redirect to a local HTTP
listener. On Windows, `HttpListener` needs a URL ACL set up first. A browser that is already signed in to EA would
silently reuse that session.

## Decision
- Authorize at `https://accounts.ea.com/connect/auth` and exchange at `https://accounts.ea.com/connect/token` as
  `JUNO_PC_CLIENT` with PKCE (S256), `pc_sign`, and `prompt=login`, so adding a second account signs in as the
  account the user actually chooses.
- Ask the token endpoint for `token_format=JWS`: downstream EA services expect the JWS/JWT form of the access token.
- Snow registers itself as the OS handler for the `qrc` scheme. When the browser follows the redirect, the OS starts
  Snow with the URL, and Snow forwards its query to `http://127.0.0.1:31033/auth` (never sent to EA), where the
  sign-in command waits.
- The loopback listener is a raw `TcpListener` on 127.0.0.1, not `HttpListener`, to avoid the Windows URL ACL.
- Unregistering removes the `qrc` handler only if it is Snow's: the EA app registers `qrc` too, and its handler stays.
- A failed token response's body is put in the error message: it may carry an OAuth error code and never contains
  tokens. Token values themselves are never logged.
- A refresh answer without a `refresh_token` keeps the one that was sent: OAuth lets the server leave it out when it
  stays valid, and saving the missing value would sign the account out at the next expiry.

## Consequences
- Sign-in depends on EA keeping the JUNO client, secret and redirect unchanged.
- Snow and the EA app compete for the `qrc` scheme; whichever registered last receives the redirect.

## Where
- `src/Snow.Core/Auth/OAuthOptions.cs` (`OAuthOptions`)
- `src/Snow.Core/Auth/AuthorizationRequest.cs` (`AuthorizationRequestBuilder.BuildAsync`)
- `src/Snow.Core/Auth/CallbackListener.cs` (`CallbackListener`)
- `src/Snow.Core/Auth/QrcScheme.cs` (`QrcScheme`)
- `src/Snow.Core/Auth/TokenClient.cs` (`TokenClient.BaseForm`, `TokenClient.SendAsync`, `TokenClient.RefreshAsync`)
- `src/Snow.Core/Auth/TokenSet.cs` (`TokenSet`)
