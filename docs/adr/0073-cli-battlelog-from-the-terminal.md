# The CLI opens Battlelog signed in through a one-time SSO address and serves Battlelog's local launcher

Status: Accepted

## Context
Battlelog launches and tracks BF3, BF4 and Hardline through a local "web plugin" server that the EA app provides on
`127.0.0.1:3215` and `127.0.0.1:4219`, and through LSX once a game runs. Battlelog's website also checks that the
browser reports Windows. Signing a browser into Battlelog needs a one-time, short-lived SSO code from the EA login.

## Decision
- `battlelog [bf3|bf4|bfh]` builds a one-time sign-in address from the EA access token and opens it in a browser that
  reports Windows, so Battlelog's OS check passes; `--print` shows the address instead.
- `serve` hosts the local Battlelog launcher on those ports plus LSX when an LSX title launches, so Battlelog can
  launch and track the games with no EA app. It runs until Ctrl+C, and games start on the browser's Play/Join POST.
  `--presence online|invisible|off` and `--no-battlelog` override the saved settings for that run.
- `bl-get <path>` fetches a Battlelog page as JSON, signed in, for working out Battlelog's endpoints.

## Consequences
- The EA app must not run its own launcher on the same ports at the same time.

## Where
- `src/Snow.Cli/Commands/HostCommands.cs` (`BattlelogAsync`, `ServeAsync`)
- `src/Snow.Cli/Commands/LibraryCommands.cs` (`BattlelogGetAsync`)
