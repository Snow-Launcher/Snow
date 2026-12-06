# snow:// links and URL-scheme registration

Status: Accepted

## Context
Links from Battlelog pages, Discord and the desktop need to start a join or a launch. Game and action order varies
between sources. Venice Unleashed identifies servers by a 32-hex-digit id without dashes, Battlelog by a GUID. On
Linux, desktop entries live in `$XDG_DATA_HOME/applications` (`~/.local/share`), which is .NET's
`LocalApplicationData`; `ApplicationData` is `~/.config`, where `xdg-mime` never looks. `xdg-mime default` writes the
handler into `mimeapps.list`. A desktop entry is started by a browser or session that does not have the user's shell
environment, so a program built against a .NET outside the system locations (e.g. `~/.dotnet`) cannot find it
without `DOTNET_ROOT`.

## Decision
- Canonical form `snow://<game>/<action>[/<serverGuid>][?pw=&role=&squad=]`; game and action may be in either order;
  without an action, a GUID means join and no GUID means launch. `squad` is a persona id (digits) whose squad to join.
  `vu` joins by VU's server id. Games: `bf3`, `bf4`, `bfh`, `bfv`, `vu`.
- Query values are form-encoded, as the website's `URLSearchParams` writes them: `+` is a space and a literal plus
  is `%2B`. Read as plain percent-encoding, a password with a space arrived with a `+` in it.
  `bfv` only launches: Battlefield V has no way in from outside onto a server, so a `bfv` join link is refused with
  that reason instead of failing later in the Battlelog join.
- Windows: `HKCU\Software\Classes\snow` (and `qrc`). Linux: `snow.desktop` / `snow-qrc.desktop` in
  `LocalApplicationData/applications`, made default with `xdg-mime`.
- The entry's `Exec=` is `env DOTNET_ROOT="<root>" "<exe>"` when the running .NET is neither self-contained nor in
  `/usr/share/dotnet`, `/usr/lib/dotnet` or `/usr/lib64/dotnet`.
- Removal deletes the entry and the `x-scheme-handler/<scheme>` line from `mimeapps.list` (in `~/.config` and the
  applications folder) only where it names Snow's own entry.

## Where
- `src/Snow.Core/Battlelog/SnowScheme.cs` (`SnowLink.Parse`, `SnowScheme`)
- `src/Snow.Core/Auth/QrcScheme.cs` (`QrcScheme.RegisterLinux`)
- `src/Snow.Core/Platform/DesktopExec.cs` (`DesktopExec.For`)
- `src/Snow.Core/Platform/LinuxUrlHandler.cs` (`LinuxUrlHandler.Remove`)
