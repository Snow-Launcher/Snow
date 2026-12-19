# Switching a game's runner keeps the game findable; Proton prefixes link pfx to themselves; Steam launch is Windows-only in the app

Status: Accepted (launch warning replaced by 0122)

## Context
A game whose runner changes without a chosen prefix moves to that runner's default prefix (ADR 0029). Snow installs
games into the prefix's own `drive_c/Program Files/EA Games` by default, and looks for an install only in the current
prefix's registry, its `drive_c` and the home folder. After a switch the game was therefore "not installed", and the
Repair the app recommends couldn't be offered. Proton's script always runs the prefix at
`$STEAM_COMPAT_DATA_PATH/pfx`, while Snow's tools (`reg`, `cmd`, `wineboot` checks) use the prefix itself; a Proton
prefix not named `pfx` (one chosen in the app or with `snow wine set prefix`) gave a game prefix nested inside
Snow's. umu avoids this by linking `pfx -> .`; GE-Proton 11 accepts that link (checked on a throwaway prefix:
`system.reg` lands in the folder itself). `snow pb` without a game set PunkBuster up in the general prefix only.
Launching a Steam copy through Steam (ADR 0100) only happens on Windows, yet the app showed its switches on Linux.

## Decision
- `WineConfig.KnownPrefixes` lists the general prefix, each runner's default prefix and each game's own prefix. On
  Linux the install search also looks in the `drive_c` of every known prefix besides the current one, after the
  current prefix's registry and folders.
- A launch or join of a game found in another prefix that isn't registered in the current one warns once: the game
  was set up in another Wine prefix; if it doesn't start, use Repair or `snow setup <game>`. Snow doesn't run the
  setup by itself: it runs installers and PunkBuster's updater, which show windows and take minutes.
  This warning is not in the code (it was already missing on 2026-12-06); its unused helper `OtherPrefixHolding`
  was removed on 2026-12-19.
- Before starting Proton for a prefix not named `pfx`, Snow links `<prefix>/pfx -> .` when nothing is there yet. An
  existing `pfx` folder or link is left alone.
- `snow pb` groups the games by their prefix and sets PunkBuster up once per prefix, inside that game's scope.
- The running app reloads `wine.json` when its write time changes, so `snow wine <game> set ...` from a terminal
  counts at the next start; before, a game kept the setup Snow had read at startup.
- `snow touchup <game>` runs in the game's own setup, like `snow setup`.
- `snow doctor` checks the runner, the prefix, 32-bit support and (plain Wine) DXVK for every game whose own setup
  differs from the general one.
- The app shows "Launch Steam copies through Steam" and a game's "Launch via Steam" only on Windows.

## Consequences
- A game stays visible after a runner switch, and Repair or `snow setup` registers it in the new prefix (registry,
  license, PunkBuster, DXVK). The old prefix keeps its registry entries and saves until the user removes it.
- Uninstalling a game found in another prefix cleans the current prefix's registry only.
- A Proton prefix that Proton already nested (`<prefix>/pfx` is a real folder) stays split; pointing Snow at the
  inner `pfx` fixes it.
- Steam copies on Linux launch directly in Snow's prefix; there is no route through Steam's Proton yet.

## Where
- `src/Snow.Core/Platform/WineConfig.cs` (`KnownPrefixes`), `src/Snow.Core/Platform/IWineEnvironment.cs` (`OtherPrefixes`)
- `src/Snow.Core/Game/InstallLocator.cs` (`SearchRoots`)
- `src/Snow.App/LaunchTools.cs` (`WarnIfSetUpElsewhere`)
- `src/Snow.Core/Platform/Wine.cs` (`LinkProtonPrefix`)
- `src/Snow.Cli/Commands/WineCommands.cs` (`PunkBusterCommandAsync`)
- `src/Snow.Gui/ViewModels/SettingsViewModel.cs` (`ShowSteamLaunch`), `src/Snow.Gui/ViewModels/GameViewModel.cs` (`IsSteamCopy`)
