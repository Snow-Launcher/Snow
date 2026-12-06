# Snow's console output never contains tokens or signed URLs

Status: Accepted

## Context
Users paste terminal output into issues and chats. Several values Snow handles are credentials: EA access tokens, the
one-time Battlelog SSO address, and the short-lived signed `verify` token in EA CDN URLs. Exceptions can carry request
details, and stack traces add noise without helping users.

## Decision
- Unhandled errors print only `Error: <message>`, with no token values and no stack trace.
- `download-info` prints CDN URLs with the `verify` token redacted (`RedactVerify`).
- `battlelog --print` is the one place a sign-in address is shown on purpose: it is one-time and short-lived, and
  opening it signs that browser in.

## Consequences
- Debugging a failure may need a debugger or a debug flag rather than the default output.

## Where
- `src/Snow.Cli/Program.cs`
- `src/Snow.Cli/Commands/GameFileCommands.cs` (`DownloadInfoAsync`, `RedactVerify`)
- `src/Snow.Cli/Commands/HostCommands.cs` (`BattlelogAsync`)
