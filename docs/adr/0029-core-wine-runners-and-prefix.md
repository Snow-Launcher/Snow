# Games run through a configurable Wine, Proton or umu runner in a Snow-owned prefix

Status: Accepted, amended by 0120 (default prefixes move to `~/Games/Snow/Prefixes/{wine,proton,umu}` and games out of the prefix on Linux; the old defaults stay while in use)

## Context
Snow itself stays native on Linux: its LSX and Battlelog servers are plain loopback TCP, which the game inside Wine
reaches unchanged. Only the game's side needs Wine. Users use plain Wine, Valve's Proton script outside Steam, or
umu-launcher (Proton inside the Steam Linux Runtime). A `snow://` link opened by the desktop has no shell
environment. Proton keeps its prefix at `<compat data>/pfx` and needs `STEAM_COMPAT_DATA_PATH` and a
`STEAM_COMPAT_CLIENT_INSTALL_PATH` (it only reads optional bits, so any Steam install, or none, works). umu uses
`WINEPREFIX` as the prefix itself (it links `pfx -> .`) and resolves `PROTONPATH=GE-Proton` to the newest GE-Proton.
Running a Wine tool with a different Wine version than the prefix's can upgrade or damage the prefix. .NET splits a
command line by Windows argv rules and Wine re-joins it, so passing it as-is gives the game the same command line as
on Windows. Mono and Gecko install prompts would block an unattended `wineboot`, and no EA game needs them.
`wineboot` returns before wineserver has flushed `system.reg`. Wine's WMI reads the GPU through dxgi, and Wine 9's
wbemprox crashes on DXVK's native dxgi. `cmd /c vol c:` prints a localized sentence ending in `XXXX-XXXX`. The
prefix user's `Local AppData` is in `user.reg` (steamuser under Proton). Unmapped host paths are on `Z:` by default.
DXVK's info log level prints its device report and every swapchain resize.

## Decision
- `<LocalAppData>/Snow/wine.json` stores the runner, prefix, Proton and Wine paths, plus per-game overrides
  (`Games`), so link-started runs find the prefix; `SNOW_RUNNER`, `SNOW_WINEPREFIX` (or `WINEPREFIX`),
  `SNOW_PROTON`, `SNOW_WINE` override it for one run. Per-game scopes flow through `AsyncLocal`.
- Default prefixes live under `~/Games` (games are large; never the shared `~/.wine`): `Snow`, `Snow-Proton/pfx`,
  `Snow-umu`. A game override with another runner but no prefix gets that runner's default prefix.
- Tools (`reg`, `wmic`, `cmd`, `wineboot`) run with the runner's own Wine: Proton's bundled `files/bin/wine`, and for
  umu `umu-run` itself. Their stdout is read as Latin-1 and stderr drained. Under umu, every tool except `wineboot`
  runs with `PROTON_VERB=runinprefix`: umu's default `waitforexitandrun` waits until nothing else runs in the prefix,
  so a registry call made while a game ran (the EA stub's restore on quit, for example) hung until the game ended,
  and calls queued up behind each other (seen 2026-12-05; with `runinprefix` a `reg query` next to a running program
  took 3 s).
- The prefix user's `Local AppData` comes from `user.reg`; before the prefix has one, it is
  `drive_c/users/<user>/AppData/Local` with `steamuser` under Proton and umu and the login name under plain Wine
  (`Wine.PrefixUser`). Everything that needs that folder (VU's client, ADR 0028) asks `Wine.LocalAppData`.
- Prefix creation: `wineboot -i` with `WINEDLLOVERRIDES=mscoree,mshtml=` (Proton/umu build the prefix on first run of
  anything), then wait up to 60 s for `system.reg`.
- Plain Wine then gets `regsvr32 /s mshtml.dll` (with `mscoree=` only), and so does an older plain Wine prefix before
  an installer step when its `system.reg` lacks `PROTOCOLS\Handler\res` (`Wine.EnsureResProtocol`). Turning mshtml
  off during `wineboot` also leaves the `res://` protocol unregistered, and EA's Touchup reads a game's
  `GDFBinary_*.dll` through `res://`: Hardline's installer step failed with "IGameExplorer2::InstallGame failed
  (80004005)" and exit code 3 in a fresh plain Wine 11 prefix (msxml's bind ended in `MK_E_SYNTAX`). Registering
  mshtml shows no Gecko prompt; only rendering HTML would need Gecko. Proton ships Gecko, so its prefixes have it.
- Setup steps that run under Wine (Touchup, PunkBuster's tools, the uninstaller, `wineboot` for Proton and umu) start
  through `Wine.StartQuietly`, which reads and drops Wine's own output. Their progress comes from the installer log and
  Snow's messages; Wine, Proton and DXVK chatter (hundreds of `D7VK` and `ProtonFixes` lines per setup) no longer
  reaches the terminal or the app's log. Games keep their output.
- Before Touchup under Wine, Snow removes the game's Game Explorer entries (`GameUX\Games` keys whose
  `ConfigApplicationPath` is the game folder). Wine can't update an existing entry: a second Touchup in the same
  prefix failed with "IGameExplorer2::InstallGame failed (80070005)" and exit code 3. Touchup writes them again.
- Before a start under umu, Snow looks at the processes in the game's prefix (`PrefixProcesses`), because umu's
  `waitforexitandrun` holds the new start until every Wine process there has ended. A Windows exe outside
  `C:\windows`, Proton's own folders and Snow's `snow-*` helpers is a program: when that is the game itself, it is a
  server switch and nothing is asked; another program ("bf4.exe is still running in the same Wine prefix") stops the
  start with that message. Without a program, whatever runs there is left over from an earlier run (Wine services,
  `wineserver`, umu's runtime, Snow's relay or Discord bridge without their game). Snow first gives them 10 s to end by
  themselves, since its own registry tools leave a short-lived `wineserver`; then the app asks "Stop them and start?"
  and stops only those processes on yes. A start without a way to ask (the terminal) warns with the process ids.
  `snow doctor` reports leftovers in an umu prefix. Plain Wine and Proton's `run` don't wait, so they aren't checked.
- `wmic` runs with `WINEDLLOVERRIDES=dxgi=b;winedbg.exe=d`. `WINEDEBUG=-all` and `DXVK_LOG_LEVEL=warn` unless set.
- umu: `PROTONPATH` (GE-Proton by default) and `GAMEID=0` unless set. Snow uses `umu-run` from PATH, else its own
  pinned copy (umu-launcher 1.4.4 zipapp, sha256-checked).
- Every game keeps `GAMEID=0`; Snow gives no game its own umu ID (checked 2026-12-05 against GE-Proton11-16 and
  umu-launcher 1.4.4). A real ID only helps when protonfixes has a script for it, and an ID of the form
  `umu-<Steam app ID>` also makes umu set `SteamAppId`/`SteamGameId`, so the game and Proton treat it as a Steam copy.
  - umu's database has five EA store entries and none of Snow's games. protonfixes has no fix and Proton no per-game
    setting for Battlefield 3, 4, Hardline, 1, V, 2042, The Sims 4 or Apex.
  - The only EA games with fixes: Plants vs. Zombies GOTY (3590), whose fix closes the game on its first start and
    expects Steam to start it again, which Snow does not; Crysis Remastered (1715130) and Madden NFL 21 (1239520),
    which only install vcrun2019; Titanfall 2 (1237970), which only undoes the Northstar mod.
  - Looking like a Steam copy is a risk for EA games (The Sims 4 already tripped over Steam detection on Windows, and
    2042 and Apex run EA's anti-cheat). Fixes Snow's games need are made in Snow itself (for example VU's C++
    runtime, ADR 0028).
  - Revisit when one of those games has problems under umu, or protonfixes gains fixes for Snow's games; set the ID
    for that game only.
- DXVK 3.1.1 (pinned, sha256-checked) is installed only for plain Wine (Proton and umu bring their own): only the
  known DLLs (`d3d8 d3d9 d3d10core d3d11 dxgi`) are extracted from `dxvk-<ver>/<arch>/`, 64-bit ones to `system32`
  and 32-bit to `syswow64` (32-bit prefix: `system32`), with `native,builtin` overrides in
  `HKCU\Software\Wine\DllOverrides`. A Wine upgrade puts Wine's builtins back, so the DLLs themselves are checked for
  "Wine builtin DLL" in their header, not just the marker file.
- The app edits `wine.json` like the CLI does (load what's saved, change it, save), through `WineSetup`, and writes
  nothing when a change changes nothing (a ComboBox writing back its own selection must not save or loop). Its
  controls show the saved values without the environment; a set `SNOW_RUNNER`/`SNOW_WINEPREFIX`/`WINEPREFIX`/
  `SNOW_PROTON`/`SNOW_WINE` is shown as "ignored" next to the value it beats. Saving reloads `Wine.Config`, and the
  host reloads it on `settings-changed`, so the next start uses it without a restart.
- A game's "own setup" starts as an override with only the runner pinned (what it ran with before); everything else
  stays inherited until changed. "Use the general setup" removes the override. In an override, Wine `""` means the
  system's wine (`null` inherits); Proton can only be inherited or set, since an empty value already means inherit.
- Proton builds offered for picking are folders with a `proton` script in Steam's and umu's
  `compatibilitytools.d`, `steamapps/common` (native and Flatpak Steam) and `/usr/share/steam/compatibilitytools.d`,
  deduplicated by their real path (`~/.steam/root` links to `~/.local/share/Steam`), newest version first.
- The app shows these settings on Linux only. Games are registered inside their prefix (registry, EA folders), so
  the app warns that a game may need Repair after it moves to another prefix; it doesn't move prefixes itself.
- With System Wine, Snow shows the Wine version (`wine --version`, read once per binary) under the runner in Settings
  and on game pages, and in `snow doctor`. A version older than the one Snow is tested with (`WineVersion.Tested`,
  11.0 on 6 Dec 2026) gets a note that games may not start and that umu brings its own tested Proton; the doctor shows
  it as `[warn]`, not as a problem. Snow doesn't update Wine itself: that needs root and differs per distro. umu stays
  the default for new installs, so this only reaches people who chose System Wine. Raise `Tested` when a newer Wine
  has been tried.

## Where
- `src/Snow.Core/Platform/Wine.cs` (`Wine`)
- `src/Snow.Core/Platform/WineConfig.cs` (`WineConfig`, `WineRunner`)
- `src/Snow.Core/Platform/Umu.cs` (`Umu`)
- `src/Snow.Core/Platform/Dxvk.cs` (`Dxvk`)
- `src/Snow.Core/Platform/WineSetup.cs` (`WineSetup`), `src/Snow.Core/Platform/ProtonBuilds.cs` (`ProtonBuilds`)
- `src/Snow.Gui/ViewModels/WineSetupViewModel.cs` (Settings, Wine and the game page's Wine block)
