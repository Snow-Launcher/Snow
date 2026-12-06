# Snow sets up PunkBuster itself with EvenBalance's pbsvc and pbsetup, writing pbsetup's game list directly

Status: Accepted

## Context
Battlefield 3, 4 and Hardline servers require PunkBuster. The games ship an outdated client that servers kick, and
the game's own touchup does not set PunkBuster up. EvenBalance provides two tools:
- the game's bundled `__Installer/punkbuster/redist/pbsvc.exe`, which installs the PnkBstrA/PnkBstrB services and runs
  silently with `/i --no-prompts --no-display --i-accept-the-pb-eula`;
- `pbsetup.exe`, which downloads the current client files (`pb/pbcl.dll`, or only `pb/pbcl.d64` for a 64-bit-only game
  such as BF4) into each game on its list. With `-q -u` it updates once, but it always shows a small "update in
  progress" window that closes itself; there is no option to hide it.

`pbsetup`'s game list is `pbuser.htm` next to the exe: one `<p> game <abbr> <path>\` line per game, CRLF-terminated.
Its `-ag` option adds a game, but even with `-q` it waits on a "Game was added to the list" box that needs a click.
EvenBalance's HTTPS certificate chain is incomplete (clients that do not fetch missing intermediates reject it), and
their own download page links `pbsetup.zip` over plain HTTP. The case of the bundled installer's folder names is not
the same across games. The tools write to Program Files and install services.

## Decision
- `PunkBuster.InstallServicesAsync` runs the bundled `pbsvc.exe` silently, found by a case-insensitive walk of
  `__Installer/punkbuster/redist`.
- `PunkBuster.EnsurePbSetupAsync` downloads `http://www.evenbalance.com/downloads/W/gui/pbsetup.zip` once into Snow's
  tool folder and extracts `pbsetup.exe`.
- `pbsetup.exe` is extracted to `pbsetup.exe.part` and moved into place only once it is complete; the part file is
  deleted on any failure (`ExtractPbSetup`). An existing `pbsetup.exe` is reused, so it must never be partial.
- The download stays on HTTP. Snow cannot validate EvenBalance's HTTPS chain (above), and trying HTTPS first with
  an HTTP fallback adds nothing against someone who can tamper with the connection, since they can make HTTPS fail.
- `pbsetup.exe` gets no Authenticode check before its elevated run: EvenBalance ships it unsigned (a copy Snow had
  downloaded, checked 2026-12-06, is a complete PE with no certificate table, while the PnkBstrA/B services it installs are signed by
  Even Balance, Inc.), so a check would block every setup. Pinning its hash was rejected too: EvenBalance can
  replace the file at the same URL, and a pinned hash would then break PunkBuster setup.
- `PunkBuster.UpdateAsync` writes each game's line into `pbuser.htm` itself (replacing that game's old line), then runs
  `pbsetup.exe --i-accept-the-pb-eula -q -u`.
- On Windows both tools run elevated (a UAC prompt); in a Wine prefix they run as-is, since the prefix user is an
  administrator. The same flags work in both.

- Both tools run with a time limit: `pbsvc.exe` 2 minutes, `pbsetup.exe` 10 minutes. In a fresh Proton-GE prefix
  `pbsvc.exe` was seen waiting forever (87 minutes) on a message box nobody could see. When the limit passes, Snow
  stops the process tree and, under Wine, any process of that name left in the prefix, then says so and asks to run
  the setup again. Services that got installed before the hang still count.

## Consequences
- The update window flashes briefly; that cannot be avoided.
- `pbsetup.zip` is fetched over unencrypted HTTP and its `pbsetup.exe` is unsigned; its integrity is not checked
  beyond being a valid ZIP with a `pbsetup.exe`, and on Windows it runs elevated. Someone who can tamper with that
  download, or write Snow's tool folder, can get code run as administrator after the user accepts the UAC prompt.
- A partial `pbsetup.exe` left by a version before the `.part` extraction is still reused; deleting
  `%LocalAppData%/Snow/punkbuster/pbsetup.exe` fetches it again.
- If EvenBalance changes the `pbuser.htm` format, the list written by Snow stops working.

## Where
- `src/Snow.Content/Install/PunkBuster.cs` (`BundledServiceInstaller`, `ClientInstalled`, `InstallServicesAsync`,
  `EnsurePbSetupAsync`, `ExtractPbSetup`, `UpdateAsync`, `AddGame`, `RunAsync`)
- `src/Snow.Cli/Commands/WineCommands.cs` (`PunkBusterCommandAsync`, `SetUpPunkBusterAsync`)
