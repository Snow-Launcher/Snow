# Snow

Snow downloads, updates and starts your EA games on Windows and Linux, without the EA app. It was made for Battlefield 3,
4 and Hardline: Battlelog's Play and Join buttons work again, and so does its launch bar. Other EA games (The Sims 4,
Battlefield 2042 and more) install and start through Snow too.

Snow isn't made by or affiliated with Electronic Arts. EA and its games and services are trademarks of Electronic Arts Inc.

## What it does

- **Battlefield 3, 4 and Hardline:** Battlelog's Play and Join buttons start the game through Snow. Play in Snow
  starts BF3's and Hardline's campaign; BF4 opens its own launcher, with Campaign in Snow's Play menu.
- **Server browser:** every BF3, BF4, Hardline and Venice Unleashed server, password-protected ones too, with a live
  scoreboard. Join starts the game. Find a server by name, map or mode, or find the server a player is on; filter and
  sort per game. Battlefield 1 and V servers are listed with their players; join those from the Battlefield launcher.
- **Friends:** who's online and where they play; chat with them, or join their server or squad in one click.
  Your status shows on Battlelog as well (online, away, or offline when you'd rather not be seen).
- **Downloads:** only your language, resumable, in a queue, with updates, repairs, DLCs, moving games and a speed cap.
- **Cloud saves:** synced before and after you play. When this PC and the cloud disagree, Snow asks.
- **Venice Unleashed:** installed with Battlefield 3 and started from Snow.
- **Battle reports:** your recent rounds from every account, with the scoreboard.
- **Linux:** games run through umu (Proton in Steam's runtime) or Wine, in prefixes Snow sets up and keeps tidy.

## Install

Releases are on the [releases page](https://github.com/Snow-Launcher/Snow/releases); every release lists its files with
SHA-256 checksums in `SHA256SUMS`. Snow updates itself.

### Windows 10 and 11

1. Download `snow-app-win-x64.exe` (the app) and `snow-win-x64.exe` (the command line) into one folder.
2. In a terminal in that folder, run:

   ```
   .\snow-win-x64.exe install
   ```

   This puts both in `%LocalAppData%\Programs\Snow`, adds Snow to the Start menu and your PATH, registers `snow://`
   links, and points your games at Snow instead of the EA app. Windows asks for admin rights once for that last step.
3. Start Snow from the Start menu and sign in with your EA account in the browser that opens.

Just trying it? Starting `snow-app-win-x64.exe` directly works too; Snow asks before it changes anything.

Undo everything with `snow uninstall` (add `--purge` to also remove your accounts and settings).

### Linux

Debian, Ubuntu, Mint and other apt-based systems:

```
sudo apt install ./snow-launcher_amd64.deb
snow-app
```

Any other distribution:

```
chmod +x snow-linux-x64
./snow-linux-x64 install
```

`install` puts `snow` and `snow-app` in `~/.local/bin` and adds Snow to your app menu. If `snow-app-linux-x64` sits
next to it, Snow uses that file; otherwise it downloads it. Undo it with `snow uninstall`.

Games run through umu-launcher with GE-Proton by default; Snow downloads both itself. System Wine works too. Snow asks
before any change to your system (for example letting games show their ping), and you can do those steps by hand
instead.

## First steps

- **Sign in:** Snow opens EA's sign-in page in your browser. Several accounts can be signed in; switch between them in
  the app.
- **Install a game:** pick it in the library and click Install. Snow asks where to put it the first time.
- **Play:** click Play, or use Battlelog as before. Snow runs in the tray, so Battlelog's buttons keep working with the
  window closed.
- **Command line:** `snow help` lists everything the app can do, for scripts and servers without a desktop.

## Known limits

- The campaigns of Battlefield 3, 4 and Hardline start through Battlelog. Offline, or with Snow set to Offline, Snow
  starts them in the games' own offline mode instead, where progress doesn't reach Battlelog.
- Battlefield 2042 uses EA's anti-cheat, which works on Windows but not under Wine or Proton.
- Battlelog stopped recording Hardline battle reports in June 2025, so only older rounds show.
- Battlelog's own pages and protocols are undocumented; when EA changes them, parts of Snow may need an update.

## Building

You need the .NET 10 SDK (`global.json` pins the feature band). On Linux, `x86_64-w64-mingw32-gcc` (MinGW) is
optional: with it, the build also makes the two small Windows helpers that games under Wine use (the Discord bridge and
the game-state relay).

```
dotnet build
dotnet test
dotnet run --project src/Snow.Gui     # the app
dotnet run --project src/Snow.Cli     # the command line
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for how the code is organised and what a change needs.

## License

Snow is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as
published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version.
It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See [LICENSE](LICENSE) for the full text.
