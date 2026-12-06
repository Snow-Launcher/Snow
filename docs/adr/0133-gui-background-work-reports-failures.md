# Work the desktop app starts without waiting reports its failures

Status: Accepted

## Context
Buttons and events in the desktop app start async work and return at once (`_ = MoveAsync()`). An exception in that
work was never looked at: the busy text disappeared and nothing said why. A few `async void` methods could even end
the app on an exception.

## Decision
- Work that isn't awaited goes through `UiTask.Run(task)`. It watches the task, ignores cancellation, writes the full
  exception to the log and raises `UiTask.Failed`. The app shows that as a warning ("Something went wrong: …") through
  the normal reporter, so it lands in the toasts and the logs page.
- No `async void` methods; event handlers start a task through `UiTask.Run`.
- Unobserved task exceptions are logged and marked observed as a last safety net.
- Commands are not disabled while their work runs. Some work runs for the whole game session, and the same button
  closes the game again.

## Consequences
- An unexpected failure is visible once. Work that already shows its own error keeps doing so; `UiTask` only sees
  what escapes.
- The GUI project has no tests, so this is covered by build and manual checks.

## Where
- `src/Snow.Gui/ViewModels/UiTask.cs`, `src/Snow.Gui/App.axaml.cs`
- All view-models and views in `src/Snow.Gui`
