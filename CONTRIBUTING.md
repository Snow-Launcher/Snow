# Contributing to Snow

Thanks for helping. Bug reports, tests on setups we don't have, and code are all welcome.

## Reporting a problem

Open an issue with:

- what you did, what you expected and what happened;
- your system (Windows version, or Linux distribution) and, on Linux, the runner (umu, System Wine or Proton);
- the game and, for Battlefield, how you started it (Snow's Play, Battlelog, a server join);
- Snow's log: in the app, turn on the Debug setting and open Logs; on the command line, add `--verbose`.

Remove anything personal from logs before you post them: e-mail addresses, tokens, auth codes (`-AuthCode …`), and
persona or account ids you don't want public.

## Building and testing

You need the .NET 10 SDK. On Linux, MinGW (`x86_64-w64-mingw32-gcc`) is optional; with it the build also makes the
small Windows helpers used under Wine.

```
dotnet build
dotnet test
```

Warnings are errors, and CI builds and tests every push and pull request. Run both before you open a pull request.

## How the code is organised

| Project | What it holds |
|---|---|
| `Snow.Core` | Sign-in, EA and Battlelog clients, game profiles and installs, Wine/Proton/umu |
| `Snow.Content` | Downloads, installs, the library, servers, friends and presence |
| `Snow.Activation` | Game licenses and the machine hash |
| `Snow.LocalServer` | What games talk to instead of the EA app: LSX and the local Battlelog server |
| `Snow.App` | Services the app and the command line share: launching, the download queue, cloud saves, the host |
| `Snow.Cli` | The `snow` command line |
| `Snow.Gui` | The desktop app (Avalonia), `snow-app` |
| `Snow.Analyzers` | Snow's own code rules |
| `tools/` | Small C programs for Windows built with MinGW (the Discord bridge, the game-state relay) |

The app and the command line share one "host": when the app (or `snow serve`) runs, the command line hands its work to
it.

## Rules for changes

- **No comments in code.** The analyzer (SNOW0001, SNOW0002) fails the build on them. Code should explain itself through
  names; anything that needs a why goes into an ADR. See [ADR 0005](docs/adr/0005-build-no-comments.md).
- **Decisions go into ADRs.** A change that decides something (a protocol detail, a workaround, a trade-off) gets a
  record in [docs/adr](docs/adr/README.md), or an update to the one it changes: Context, Decision, Consequences and
  Where in the code. Number new ones after the highest and add them to the index under the right section.
- **Windows and Linux both.** Snow runs natively on Windows and under Wine on Linux. Don't fix one by breaking the
  other, and don't rely on Wine-only tricks for something Windows needs too.
- **Culture-explicit formatting.** Parse and format numbers and dates with an explicit culture
  ([ADR 0003](docs/adr/0003-build-invariant-culture-formatting.md)).
- **Tests for logic.** Parsers, protocol messages and decisions belong in `tests/Snow.Core.Tests`. Fixtures made from
  real EA or Battlelog answers are trimmed and carry no personal data.
- **Ask before changing the system.** Anything that touches the system outside Snow's own folders (registry, sysctl,
  `/etc/hosts`) asks the user first and can be undone.
- **Never send personal data anywhere Snow doesn't have to.** Tokens stay out of logs; the user's e-mail goes nowhere
  but EA.

## Pull requests

Keep a pull request to one topic, describe what it changes and how you tested it (which system, which game), and say
what you couldn't test. Changes that affect launching or joining need a test on a real game, on the system they
touch.

## License

Snow is licensed under the [GNU General Public License v3.0 or later](LICENSE). By contributing, you agree that your
contribution is licensed under the same terms.
