# Changelog

## 0.1.6

### Games bought on Steam

- **The Servers tab shows Battlefield games bought on Steam again.** After the first start, Snow lost track of which game a Steam copy of BF3, BF4 or Hardline was, so the tab stayed empty or missed a game, even when switched on by hand in Settings. The same mix-up kept Play on such a game's page from going through Battlelog and hid DLCs that came with the Steam copy.
- **`snow games` lists games bought on Steam** also on accounts that bought nothing from EA.

### Battle reports

- **Battle reports are for Battlefield 3 and 4 only.** Battlelog has kept no Hardline reports since June 2025, so Hardline is gone from the Battle reports page and from its game page.

## 0.1.5

### Games bought on Steam

- **Hardline's Getaway from a Steam copy shows as installed, and by its name.** 0.1.4 found it but called it "not installed" with its offer ID as name, so Battlelog still asked to download and install it.

### Battle reports

- **No more "try again later" warning for Hardline when your account never played it.** Battlelog keeps no new Hardline reports since June 2025, so Snow now reads your older ones once and keeps them.

## 0.1.4

### Games bought on Steam

- **Hardline's Getaway counts as owned when it came with a Steam copy.** 0.1.3 still left it out, so Battlelog asked to download and install it although it was installed.

## 0.1.3

### Updates

- **Updates remove the files a new version no longer has.** Until now they stayed on disk. After Battlefield 3 1.6.0.1 that left the old 2015 patch in `Update\Patch`, loaded on top of the new game data. Files the game never shipped, such as your settings, saves or mods you added, are left alone.
- **DLCs that a game now includes are no longer separate downloads.** Battlefield 3 1.6.0.1 ships every expansion in the game itself. Snow shows Close Quarters, Armored Kill, Aftermath and End Game as "Part of the game" and removes their old `Update\Xpack` folders, which held older copies of the same maps. A repair does the same for a game that is already on the new version.

### Games bought on Steam

- **DLCs bought on Steam count as owned.** Battlelog said a DLC wasn't owned, for example Hardline's Getaway, when it was bought on Steam.
- **Steam games stay in your library when EA can't be reached.** When EA's lookup of games from other stores failed, often because EA blocked Snow for too many requests, Steam copies of BF3, BF4 or Hardline vanished from the library and the server list.

### Playing

- **A game that exited no longer shows as playing,** in Snow and on Discord.

### Battle reports

- **One game failing no longer hides the others' reports.** If EA's servers sent a web page instead of reports for one game, for example BF4, the other games' reports now still show.

### Installing

- **`snow` works in any terminal after installing by starting the app.** Before, only `snow install` added Snow to PATH on Windows.

## 0.1.2

### Games bought on Steam

- **Battlelog's Play and Join buttons now work for Battlefield games bought on Steam.** Until now Snow only answered Battlelog for games bought from EA, so a Steam copy of BF3, BF4 or Hardline made Battlelog ask for the EA app.
- **The server list shows Battlefield games bought on Steam.** A Steam copy wasn't recognised as BF3, BF4 or Hardline, so the Servers tab stayed empty for Steam-only owners.
- **Steam copies start even without the EA app.** On a PC without the EA app, Steam's Play button (and Snow's, which hands Steam copies to Steam) ended in Windows saying no app is associated with `steam2ea://`. Snow now takes these links itself when no program can open them. It never replaces a working EA app. `snow stub-ea off` undoes it.

### Servers and joining

- Server passwords are remembered, in the app and on the website.
- Joining a password-protected server from a link works when the password contains spaces.
- Ticking a game under Settings → Battlefield → Games in the server list updates the list right away.
- When EA blocks Snow for sending too many requests, the library says so, and the server list shows that message instead of claiming none of your games has servers.
- "No servers here." no longer overlaps the message shown when you have no Battlefield game.

### Installing

- An install no longer fails at the very end with "Access to the path … snow-languages.txt is denied" on a game folder Snow can't write to, for example one the EA app created. The game is installed; Snow only warns that it couldn't save which languages it has.

### Errors

- Errors are written to `errors.log` in Snow's log folder, with time, version and full details, including failed downloads. The Logs page lists it. If something goes wrong, please attach this file to your report.

### Battlelog

- Settings → Battlelog has a "Live scoreboard on Battlelog" row that opens the setup page for the BF3 scoreboard.
