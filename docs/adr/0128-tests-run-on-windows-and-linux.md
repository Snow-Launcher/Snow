# Tests run on Windows and Linux; Linux-only tests are skipped on Windows

Status: Accepted

## Context
Snow runs natively on Windows and under Wine on Linux, but CI only tested on Linux. On Windows ten tests failed:
some because `FakeWine` mapped every path the Unix way, the rest because they check Linux-only behaviour (Wine
prefixes, Proton, symlinks, Unix paths and file modes). Other Linux-only tests returned early on Windows and so passed
without checking anything.

## Decision
- CI builds and tests on `ubuntu-latest` and `windows-latest`, with the SDK from `global.json`.
- A test of Linux-only behaviour is marked `[LinuxOnlyFact]`. On Windows it shows as skipped with a reason instead of
  passing silently; there is no `if (OperatingSystem.IsWindows()) return;` in tests.
- Tests that cover code both systems run keep `[Fact]` and must pass on both. `FakeWine` maps paths like Wine's Z:
  drive on Linux and leaves them as they are on Windows, so such tests use the real paths of the system they run on.
- Wine settings (`WineConfig`) are only used on Linux, so `WineConfig.ExpandHome` turning `/games/ea` into
  `D:\games\ea` on Windows is not a bug; the tests that read those paths are Linux-only.

## Consequences
- A change that breaks Windows fails CI before it is merged.
- The skip count on Windows shows how much is tested only on Linux.
- A test that calls a Unix-only API also needs `[UnsupportedOSPlatform("windows")]` for the platform analyzer.

## Where
- `.github/workflows/ci.yml`
- `tests/Snow.Core.Tests/LinuxOnlyFactAttribute.cs`
- `tests/Snow.Core.Tests/HostPartsTests.cs` (`FakeWine`)
