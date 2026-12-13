# A downloaded game is registered by running its own touchup installer from installerdata.xml

Status: Accepted

## Context
A game downloaded from EA's CDN is not yet installed: the registry `Install Dir` key that launchers read is missing,
and prerequisites (VC++ runtimes, DirectX, PunkBuster) are not set up. Each game ships its own signed installer, the
"touchup", described in `__Installer/installerdata.xml`. DLCs have their own manifest in their own folder (BF4/BFH:
`__Installer\DLC\Xpack1\__Installer\installerdata.xml`), but their touchup path and `{installLocation}` are still
relative to the game folder.

Facts about the manifests and the touchup:
- Origin-era (PreDiP) manifests carry a single `<executable>`; newer DiP manifests declare a `<touchup>` element
  (top-level in the BF4/BFH DiPManifest, sometimes nested). `<runtime><launcher>` is the game's launcher, not the
  touchup, and its `filePath` is a registry-macro path that cannot be resolved.
- `filePath` is manifest-relative with a leading slash (`/__Installer/touchup.exe`). Manifests say `touchup.exe` while
  BF3 ships `Touchup.exe`, which only works on a case-insensitive file system.
- The arguments wrap the path in quotes (`-installPath "{installLocation}"`). A trailing backslash, as the registry's
  `Install Dir` has, escapes the closing quote under Windows argv parsing and swallows the rest of the command line.
- Not every touchup is `touchup.exe`: Medal of Honor (manifest 1.0) runs its own `/__Installer/DISK1/EASetup.exe`
  with `-silent "INSTALLLOCATION=""{installLocation}""" -locale {locale}`. That is MSI-style quoting on a Windows
  command line: inside quotes `""` is a literal quote, so the program receives the single argument
  `INSTALLLOCATION="C:\...\Medal of Honor"`. The text is correct as written for `CreateProcess`; it must not be
  re-quoted or split on spaces.
- DiP touchups also name `updateParameters` and `repairParameters` (`install -update`/`-repair`); older manifests
  only `parameters`.
- The touchup writes HKLM and installs redistributables, so on Windows it needs elevation (the `runas` verb, which
  requires `UseShellExecute`). In a Wine prefix the user is already an administrator.
- Under Wine the touchup must register the path as the game sees it (`C:\...` / `Z:\...`), not the host path.
- The touchup writes `InstallLog.txt` (UTF-16) next to itself and keeps it open; its lines show progress, and a log
  that stops changing shows a hang. A redistributable installer can hang under Wine/Proton, and the touchup waits on
  it forever.
- Under Wine, the touchup's DirectX step (`dxsetup.exe`) probes for Managed DirectX through `mscoree`. Without
  .NET/Mono that fails hard ("redistributable package (DirectX) was not installed") and aborts the touchup before it
  registers the game. With `mscoree` disabled, `dxsetup` sees no .NET, skips that probe and installs normally.

## Decision
- `GameTouchup.Resolve` takes `<executable>` or `<touchup>` (read by `InstallerManifest`, UTF-8 or UTF-16), never
  `<runtime><launcher>`, matches the executable's path ignoring case, converts the install path to the Wine path under
  Wine, and trims trailing separators before substituting `{installLocation}`.
- On Windows the substituted text is passed as the command line unchanged. Under Wine it is split once by the Windows
  C runtime's rules (`WindowsCommandLine.Split`) and handed over as an argument list, so Wine rebuilds an equivalent
  command line instead of Snow depending on .NET's own parsing of an argument string.
- `GameTouchup.RunAsync` runs it elevated (`runas`) on Windows and as-is in the Wine prefix, with
  `WINEDLLOVERRIDES=mscoree=d` added to any existing overrides; child processes inherit it, so it reaches `dxsetup`.
- It follows `InstallLog.txt` (read shared, as UTF-16), counting only lines after those present at start (a shorter
  log means a fresh one), reports step lines as progress, and ends the touchup with `TouchupStuckException` when the
  log has not changed for 10 minutes or after 60 minutes in total.
- Windows closes an unanswered permission prompt after 2 minutes and reports it like a "No" (error 1223), so a long
  install that ends unattended fails there. This is `TouchupDeclinedException`: Snow doesn't ask again by itself.
- When an install's download is complete and only its setup failed, the failed entry in Downloads becomes a setup job
  (`FinishesInstall`): retrying runs the setup and then what the install still had to do (DLCs, Venice Unleashed),
  and removing the entry keeps the files. The game doesn't start until the setup is done.
- Snow only locates and launches the game's own executable; it does not reimplement what the touchup does.

## Consequences
- Registration and prerequisites match what EA's own installer does, on both Windows and Wine.
- On Windows a UAC prompt appears for each touchup run.
- The timeouts can end a slow but working install; a stuck elevated touchup may not be killable (see the issue).

## Where
- `src/Snow.Content/Install/GameTouchup.cs` (`Resolve`, `RunAsync`, `LogLines`, `Step`, `WineStartInfo`)
- `src/Snow.Core/Platform/WindowsCommandLine.cs` (`Split`), `src/Snow.Core/Platform/Wine.cs` (`StartInfo` with an
  argument list)
- `src/Snow.Cli/Commands/GameFileCommands.cs` (`TouchupAsync`)
- `src/Snow.App/DownloadJobs.cs` (`OnlySetupLeft`, `Blocks`, `Replaces`)
