# One-time system changes on Linux are offered, asked for once, and can be undone

Status: Accepted

## Context
Games under Wine ping servers through the system; many Linux systems only allow programs with admin rights to ping,
so Battlefield shows no ping. Showing profile pictures on BF4's Battlelog pages also needs a one-time system change.
Both need the admin password.

## Decision
- Once per run, when the library contains a game with a Battlelog join and `SystemFixes.PingWorks` is false, the app
  offers to allow pings once the window has opened and the library has loaded, queued behind any dialog already
  shown (dialogs are shown one at a time), (`SystemFixes.SetPingAsync`), asking for the admin password once. "Don't ask again" is stored
  as `PingHintDismissed`. Settings > Battlefield shows the state and can undo it; when Snow cannot ask for elevation,
  it shows the terminal commands (`SystemFixes.PingCommands`).
- Turning on BF4 profile pictures makes its one-time system change; if that fails, the switch goes back.

## Consequences
- Users without a graphical elevation prompt get commands to run themselves.

## Where
- `src/Snow.Gui/ViewModels/MainViewModel.Dialogs.cs` (`OfferPingFixAsync`)
- `src/Snow.Gui/ViewModels/SettingsViewModel.cs` (ping and profile picture settings)
- `src/Snow.Gui/Views/SettingsView.axaml`
