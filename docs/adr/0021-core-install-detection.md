# Installs are found from EA's install-check path, the registry, and the DiP manifest

Status: Accepted

## Context
EA's catalog field `installCheckOverride` / `executePathOverride` encodes a registry-anchored path such as
`[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Battlefield 3\Install Dir]\bf3.exe`: hive, key and value name in brackets, then
the check file relative to the folder that value holds. For most games the check file is the root exe; some nest it
and it is not an exe (The Sims 4: `Data\Client\ClientFullBuild0.package`). For those, the launch exe is in the DiP
manifest `<install>\__Installer\installerdata.xml`, as `<runtime>...<launcher><filePath>[REGREF]Game\Bin\TS4_Launcher_x64.exe</filePath>`,
where the bracket prefix stands for the install folder. EA's manifests and registry do not always match on-disk
casing; Wine matches paths case-insensitively. The registry is authoritative once a game's touchup has registered
it; a fresh install may not be registered yet. The EA app installs into `Program Files\EA Games\<folder>`, where the
folder is the catalog's `installationDirectory` ("Battlefield 3"), not the display name
("Battlefield 3™ Limited Edition").

## Decision
- Parse the install-check field into key, value and check path, dropping the hive (HKLM is always read) and keeping
  the check path relative.
- Locate: a configured folder, else the registry (both the key and its WOW6432Node twin), else a search of common
  roots (`Games`, `Origin Games`, `EA Games`, `Program Files[ (x86)]\EA Games|Origin Games` on every fixed drive on
  Windows; the prefix's C: and the home folder on Linux).
- Under Wine the registry file can name a folder that was just moved (Wine's live registry changes before its file);
  only then ask Wine live, since that starts a Wine process.
- Validate by the check file; if it is not an exe (or is an installer program), take a launcher from the manifest's
  `<runtime><launcher>` entries only, never from `<touchup>`/`<executable>`: the touchup and anything under
  `__Installer` (`touchup.exe`, `EASetup.exe`, `Cleanup.exe`) is an installer, not the game. Among the launchers,
  prefer non-trial ones (BF1 and 2042 list the `-trial` launcher first), then visible ones, then ones without their own
  `contentID`, then the 64-bit one on a 64-bit OS or Wine prefix (BF4 lists `BFLauncher.exe` and `BFLauncher_x86.exe`);
  a launcher that `requires64BitOS` is skipped on a 32-bit one. The chosen launcher's `<parameters>` become the
  launch's command line; `executeElevated` is recorded and warned about on Windows but not followed, since an
  elevated start cannot carry the EA environment Snow passes on.
- A check file that belongs to the installer says nothing about which game a folder holds. Battlefield 2042,
  Battlefield 6 and Apex have `__Installer\installerdata.xml` itself, which every EA game has. A folder then only counts
  as that game if its manifest names the game's registry key in a `<launcher>`'s `<filePath>` or lists its content ID.
  Either is enough: the content ID alone would miss editions with an ID the manifest doesn't list (The Sims 4 EA Play
  Edition). Without this, the search through other launchers' folders took Mirror's Edge Catalyst for Battlefield 2042.
- Older manifests (`<game manifestVersion="1.0"–"3.0">`: Mass Effect 3, Crysis 2, Dead Space 2/3, Medal of Honor,
  Battlefield 3; and DiP manifests with an empty `<runtime/>`: Jade Empire, Mirror's Edge, Crysis Warhead) name no
  launcher. Then the catalog offer's `executePathOverride` (same bracket form) names the exe; it is
  refused if it points at an installer program.
- Join EA's Windows-style relative paths case-insensitively segment by segment on Linux.

## Where
- `src/Snow.Core/Game/InstallCheckOverride.cs` (`InstallCheckOverride.Parse`)
- `src/Snow.Core/Game/InstallLocator.cs` (`InstallLocator`)
- `src/Snow.Core/Game/DipManifest.cs` (`DipManifest.FindLauncher`, `Ordered`, `FromExecutePathOverride`)
- `src/Snow.Core/Game/InstallerManifest.cs` (`InstallerManifest`, `IsInstallerProgram`, `IsFor`)
- `src/Snow.Content/Library/GameCatalog.cs` (`GameCatalogEntry.ExecutePathOverride`), `src/Snow.App/GameResolver.cs`
  (`BuildProfile`), `src/Snow.App/Launch/DirectLauncher.cs`
- `src/Snow.Core/Platform/HostPath.cs` (`HostPath`)
