# Uninstall runs EA's own Cleanup.exe first; moving a game rewrites every registry value naming its folder

Status: Accepted

## Context
A game's Uninstall entry runs EA's `Cleanup.exe uninstall_game`, which undoes what the installer step did. Without
`-quiet` it first asks "uninstall?" in a dialog that under Wine never shows. On Windows it writes under Program Files and
HKLM and needs admin rights. Registry values for a game (its key and DLC subkeys, its Uninstall and GameUX entries) hold
its folder in plain paths and quoted command lines. A folder name can be a prefix of another ("Battlefield 4" vs
"Battlefield 4 Premium").

## Decision
- Uninstall runs the game's uninstaller with `-quiet` (elevated with `runas` on Windows), waits up to 3 minutes, then
  removes whatever is left: the folder, the uninstaller's own `EAInstaller\<game>` folder, the registry keys that name
  it, and Snow's notes. The OOA license is kept.
- Only a folder that has the game's executable or EA's installer data, and is not a drive root, home or Program Files,
  is deleted or moved. On Windows a game may sit directly on a drive (`F:\STAR WARS Battlefront II`), unless that folder
  also holds other games' folders.
- The game's Uninstall entry is the one whose `InstallLocation` is the game folder, or the one the manifest names in
  `<uninstall><path>[HKEY_LOCAL_MACHINE\...\Uninstall\{GUID}\UninstallString]` (every DiP manifest has it; of the older ones Hardline,
  Dragon Age, Dragon Age II and Crysis 2 do).
- A game whose Uninstall entry is `steam.exe steam://uninstall/<app>` is handed to Steam, not elevated. `steam.exe` keeps
  running when it is the first Steam process, so its exit says nothing: the game is gone when Steam deletes
  `appmanifest_<app>.acf`. If Steam doesn't start removing it within 3 minutes (the user may have cancelled), Snow deletes
  nothing, or Steam would still list the game as installed. Steam cleans up the registry itself.
- Removing a DLC deletes only its own folder inside the game's.
- Moving a game reads the registry entries first, moves the files (copy then delete across drives, after a space check),
  then replaces the old folder in every value where it appears as the folder itself or a path inside it.

## Consequences
The game, Snow and EA's uninstaller all find a moved game. Uninstall is safe against deleting unrelated folders.

## Where
- `src/Snow.App/GameUninstall.cs` (`GameUninstall`)
- `src/Snow.App/GameMove.cs` (`GameMove`)
