# Changing the Wine setup asks first and can set the games up; a game not set up in its prefix says so

Status: Accepted

## Context
A game's setup (registry entry, license, PunkBuster) lives in a Wine prefix. Changing the runner, the prefix or a
game's own setup can move installed games to a prefix where they aren't set up; they may then not start (no
license, PunkBuster kicks). The app saved such a change immediately, with no warning. ADR 0117 warned at launch only
when the game folder sat inside another prefix's `drive_c`; since ADR 0120 games live outside every prefix, so that
warning no longer fired. A game counts as set up in a prefix when the prefix's `system.reg` has the game's registry
key and it points at the game folder; touchup writes it.

## Decision
- A game needs setup when it runs under Wine, it has a registry key and a touchup manifest
  (`__Installer/installerdata.xml`), and the current prefix's registry doesn't point at its folder
  (`InstallLocator.IsRegisteredIn`). `Locate` marks such an install (`GameInstall.NeedsSetup`); one found through the
  registry is set up by definition. This replaces ADR 0117's "found in another prefix" warning.
- A launch of such a game warns and goes on. The game page shows "Not set up in its Wine prefix yet" and "Set up"
  instead of Play; the tile says "Needs setup"; `snow locate` prints the hint.
- Setup is a download-queue job (`JobKind.Setup`, `GameSetup.SetupAsync`): it runs one at a time with the other
  jobs, blocks launching while it runs and shows in Downloads.
- Every Wine change in Settings or on a game page is first applied to a copy of `wine.json`. If it moves installed
  games to a prefix where they aren't set up, the app asks before saving: "Switch and set up" (queues a setup job per
  game), "Switch only" or "Cancel" (nothing is saved). A Wine build change that keeps each game's prefix saves
  without asking.
- A Proton change, a runner change and switching a game between the general and its own setup always ask, in
  Settings and on game pages: the set-up question above when games would land in a prefix where they aren't set up,
  otherwise a plain Switch or Cancel ("Change the Proton version?", "Switch to System Wine?", "Use the general
  setup?"). While a question is open the control shows the click; after Cancel it shows the saved setting again.
- A Proton change names the version and who runs with it. It needs no new setup: Proton keeps the prefix's registry, license and
  PunkBuster, and even going back a major version only replaces the Wine files Proton itself put there (checked in
  GE-Proton11-17's `proton` script on 6 Dec 2026). The question is there so a Proton change is never made by
  accident.

## Consequences
- Switching back to a prefix the games are still set up in asks nothing.
- A game whose touchup never writes its registry key would always show "Set up"; the registry key in its profile
  must match what touchup writes.
- The install dialog's own runner and prefix choice isn't asked about: the game isn't installed yet, and install
  runs setup anyway.

## Where
- `src/Snow.Core/Game/InstallLocator.cs` (`IsRegisteredIn`, `HasSetupStep`, `Marked`), `src/Snow.Core/Platform/WineSetup.cs` (`Preview`)
- `src/Snow.App/DownloadJobs.cs` (`JobKind.Setup`), `src/Snow.App/LaunchTools.cs` (`WarnIfSetUpElsewhere`)
- `src/Snow.Gui/Services/PrefixSwitchQuestion.cs`, `src/Snow.Gui/ViewModels/WineSetupViewModel.cs`, `src/Snow.Gui/ViewModels/GameViewModel.cs`
