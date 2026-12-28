# Changelog

## 0.3.3

- **Battlefield REDSEC has its own tile in the library.** EA runs it and Battlefield 6 from the same installation, so both tiles install, update and start the same game. If you only have REDSEC, Snow now shows that instead of Battlefield 6, and lists Battlefield 6 as a game you can add when you have EA Play.
- **Fixed: Battlefield 6 could still show up twice in the library** for up to a day after updating to 0.3.2, because Snow kept using the EA Play list it had saved before.
- **EA Play trials are marked as such.** Games like College Football 27 and Madden NFL 27 that you only have as an EA Play trial looked like games you bought. They now say "EA Play trial" and show up under the EA Play filter.
- **Fixed: "Loading the description and rules from Battlelog ..." stayed on Venice Unleashed servers** if you opened one while another game's server was still loading. Venice Unleashed servers have no page on Battlelog.
- **Fixed: Snow refused to uninstall or move a game whose folder is directly on a drive,** such as `F:\STAR WARS Battlefront II`, saying it didn't look like the game's own folder.
- **Fixed: a game's page could keep showing it as installed after you uninstalled it,** until you went back to the library and opened it again. This happened when you opened the page while Snow was still loading your library.
- **Fixed: uninstalling a Steam game never finished in Snow.** Steam removed the game, but Snow waited for Steam itself to close, so the page didn't change and no message came. Snow now notices when Steam is done. It also no longer starts Steam as administrator for this.
- **Fixed: Dragon Age: Inquisition didn't accept the license Snow requested.** Snow described your PC slightly wrong for games with the same activation version, so the game requested another license from EA itself. Now one is enough.
- **Fixed on Linux: older games such as Battlefield 3 needed a new license after something was added or removed directly in the Wine prefix's C: drive.** Wine then reports a new Windows install date, which is part of how EA recognizes your PC. Snow now keeps that date the same.
- **Snow on Linux warns you when no monitor is active,** for example because the laptop's lid is closed, before it starts a game that would then request another license from EA. This affects Battlefield 4, Hardline and other games of that time.

## 0.3.2

- **Fixed: EA Sports PGA Tour, Madden NFL 25 and Madden NFL 26 couldn't connect to Snow.** These games send their version twice when they connect, once empty, and Snow turned them away, so they closed after a few seconds.
- **Fixed on Linux: Plants vs. Zombies Garden Warfare asked you to sign in to EA instead of starting.** Snow requested its license for a slightly wrong description of your PC, so the game threw it away. Other newer games got the same wrong license, but could replace it themselves. Snow now also finds and renews the wrong licenses it requested earlier.
- **Fewer activations.** Snow now keeps every license EA issued for a game and uses the one that fits your PC, instead of requesting a new one each time something changes back. Some licenses expire after about five weeks; Snow renews those. On Linux this matters most for the lock screen: some block the graphics card while it's up, so EA sees a different PC, and EA limits how many PCs can use a game.
- **Snow now says why EA refused a license.** Before, you only saw a number such as HTTP 403; now EA's own answer follows, without any sign-in data.
- **Fixed: Battlefield 6 showed up twice in the library** if you have it through EA Play and Snow also lists the EA Play games you haven't added yet.
- **Bots no longer count as players on Venice Unleashed servers,** in the app and on the website. Player counts and the sort order only include real people, and each server shows how many bots it has. Its scoreboard still lists the bots, marked as such and below the people. Turn off "Don't count bots" in the filters to count them again.
- **Fixed: long player names ran into the squad column** on a server's page and in battle reports. They're now cut off with an ellipsis.

## 0.3.1

- **Fixed: Battlefield 3, Battlefield 4 and Hardline could lose their connection while Snow's Servers page was open.** Since 0.3.0, Snow signed in to the game's server with your account every time it refreshed the list, and EA allows one sign-in per account, so your game got disconnected. Snow no longer signs in there while that game is running. Battlefield 1 and V now follow the same rule for every saved account, so a server's players show again after you close the game.

## 0.3.0

- **The download speed limit holds steadily.** Before, only the average was right: with many small files, traffic kept jumping up to your full line speed, as if there were no limit.
- **A low download speed limit no longer makes files start over.** At 2 MB/s, for example, a big file could get almost no data next to the others, restart every minute or so and finally fail.
- **Battlefield 1 servers in the server browser.** If you own Battlefield 1, the Servers page lists its servers with players, queue, map and mode, and shows each server's description, map rotation, rules and players with rank, ping, Premium and time on the server. Join starts Battlefield 1 straight onto the server, or as a spectator, and passes on the server's password.
- **Battlefield V servers in the server browser.** If you own Battlefield V, the Servers page lists its servers with players, queue, map and mode, and shows each server's description, map rotation, rules and players with their team, ping and time on the server; spectators, such as a server's admin bot, are listed apart. Battlefield V ignores a server it's started for, so you join from inside the game.
- **Battlefield 3, Battlefield 4 and Hardline servers show private servers and real player counts.** The Servers page now also lists servers that bflist.io leaves out, including password-protected ones, and the server filter saved on battlelog.com no longer hides servers from these lists. Player counts no longer include reserved slots, so servers padded with reserved slots no longer look full. A server's players show who is still joining, who only has a reserved slot and who is waiting in the queue.
- **Joining Battlefield 1 servers from Battlefield 4's launcher works with Snow.** Before, nothing happened when you picked one of their servers there.
- **Joining servers that Battlelog has no page for.** Battlelog lost the pages of many Battlefield 3 servers, and joining one ended with "Battlelog request failed (HTTP 422)". Snow now gets what it needs from EA's server list instead, and says so when that list doesn't have the server either.
- **The log now says how each join ended.** When a game stops, the log records whether you reached the server or it closed while connecting without a reason, so the Battlefield 3 join crashes that leave no error are countable instead of silent.
- **Shorter game tabs on the Servers page.** They now say BF3, BF4, BFH, BF1, BFV and VU, in one row across the full width. Point at one for its full name.
- **Run a Venice Unleashed server and play on the same PC.** `snow launch vu -server -dedicated` and `snow launch vu` now work side by side. Before, the second one ended with "Venice Unleashed is already running". Stop in the app closes only the game, not your server.
- **"Add as friend" has its own icon** in the player menu, instead of the same one as "Friends and games".
- **No more letters over offline friends' pictures.** The letter meant for friends without a picture showed through the faded ones.
- **Better server filters on the website.** You can now filter by mode, map, region and server size, and reset everything with one click. Unknown ranks and pings show a dash.
- **The website's top links no longer overlap on narrow phones.** On very small screens the header now shows just the logo, so Download, Servers and GitHub stay apart.
- **Separate server and player search.** A Servers | Players switch sits next to the search box on the Servers page. Searching servers matches the name, map and mode only, so a clan tag no longer turns up servers where some player's name contains it. Searching players lists the servers they're on, opens the server straight away when there's only one, and marks the player there. Battlefield 1 and V lists don't name their players, so the switch only shows for the other games.
- **Sort the server list.** The filters now start with Sort by: players, name, map or ping. It's kept per game, and Reset leaves it alone.
- **A shorter filter panel.** Each map pack folds into one line; packs where you've hidden maps start open.
- **Fixed: Password showed twice among the server settings filters.** Battlefield 1 and V also no longer offer a ping filter, and the server page leaves out ping columns that would only show dashes.
- **Downloads show the real download speed.** Before, Snow showed how fast the unpacked files grew, so the speed could look higher than your limit.

## 0.2.3

- **Battlefield V and other games with EA's anti-cheat start again after EA's December update on Windows.** They could close with "The title is installed in a language that you are not entitled to play", whatever the language or account.
- **Steam shows you as playing and its overlay works** when you own Battlefield 3, Battlefield 4 or Hardline on Steam and start it from Battlelog or Snow on Windows. If Steam is closed, Snow starts it first. You can turn it off with "Launch via Steam" on the game's page.
- **Steam's overlay also works after pressing Play in Steam,** for Battlefield 4 and other EA games without EA's anti-cheat.
- **Steam's Stop no longer closes Snow** when pressing Play in Steam had started Snow too. After you quit the game, Steam also no longer counts Snow as a part of it.
- **No more command line window in the taskbar** while a game started from Steam runs, and Snow's part of it ends a few seconds after the game instead of up to a minute later.
- **Snow notices when Steam or the EA app has updated a game.** Before, it kept showing the old version and offered an update the game already had, for example for Battlefield V and The Sims 4.
- **Open Snow's command line from the app:** in Settings under Troubleshooting, or from the tray icon's menu.
- **Install an older build of a game:** `snow download bf4 --build` lists the builds EA still knows, and `snow download bf4 --build 1.5.2.34169` installs one. If the game is already installed, that copy changes to the build. Updates and repairs then keep it there until you run `snow download bf4 --build live`.
- **A finished download is no longer reported as cancelled** on the command line.
- **A missed permission prompt no longer spoils a finished install.** Windows closes the prompt after 2 minutes, for example when you're away. Retry now runs only the setup instead of checking the whole game again, and removing the entry from Downloads no longer deletes the game.
- **Snow says why a game can't start next to another one.** Battlefield 3, Hardline, Battlefield 2042 and Star Wars Battlefront II close again without a message while another of them or Venice Unleashed is open. Snow now tells you which game to close first.
- **No more `sdiagnhost.exe` left running** after an EA game closes on Windows. Games start it in place of the EA app; Snow now ends the ones they leave behind.
- **`snow launch` with only a folder starts the game in that folder.** It always took it for Battlefield 3 before. The same goes for `setup`, `dlc`, `locate`, `activate` and `punkbuster`.
- **`snow downloads` finds a game by its name without the ™,** for example `snow downloads resume "STAR WARS Battlefront II"`.

## 0.2.2

- **Another EA game from Steam no longer shows up as Battlefield 2042, Battlefield 6 or Apex Legends on Linux.** For example, Mirror's Edge Catalyst appeared a second time as Battlefield 2042. If you see such a wrong entry in 0.2.1, turn off automatic game updates and don't use Set up, Update, Repair, Move or Uninstall on it: they would work on the other game's folder. If you already used Update or Repair there, let Steam check the other game's files (Properties, Installed Files, Verify integrity of game files).

## 0.2.1

### Kicks and bans

- **Snow tells you why a server kicked or banned you.** When it happens while joining, the join card shows who did it (PunkBuster, FairFight or an admin) and the server's own reason instead of an error code.
- **A notification when you're kicked or banned during a match,** or at any time after joining from Battlelog, with the same reason. You can turn it off in Settings.
- **A notification when you lose the connection to the server,** so you can see why the game closed.

### Battlefield 3 and Hardline on Battlelog

- **Joining a Battlefield 3 server from Battlelog no longer asks for Back to Karkand.** It came up on every server with that expansion in its map rotation, even while a base game map was running. Snow now tells Battlelog about all expansions that come with the game.
- **Battlelog shows the real reason when a join fails or you're kicked** instead of "Something went wrong (NaN 0)", also when the game closes right after it.
- **Steam's Play button opens Battlelog signed in** for Battlefield 3 and Hardline. Before, Battlelog could show "Wrong email or password".
- **Snow signs in to Battlelog once and stays signed in** instead of signing in again for every server list, join and friend lookup.

### Updates and repairs

- **A repair now also removes old game files that don't belong there anymore,** and so does an update of a game that Snow didn't install itself. Battlefield 3 copies from Steam or the EA app kept the 2015 patch in `Update\Patch`, and sometimes old expansion files in `Update\Xpack` folders, after Snow updated them to 1.6.0.1. If Battlefield 3 says "Your game data is corrupt", repair it once. Your settings, saves and added mods are left alone, except mods inside those old `Update\Xpack` folders.
- **Updates no longer fail with "Access to the path … is denied"** for games the EA app installed. It locked some of their folders, so Snow couldn't change or remove files there. Snow now explains this and Windows asks once for permission before anything starts. If you say no, nothing is changed. The same goes for moving such a game, removing its DLCs or downloading it again into its folder.
- **Updates and repairs remove old files before they download the new ones,** so they need less free space, and one file that fails no longer leaves the old ones behind.

### Venice Unleashed

- **The "Joined" message shows the server's name** instead of a long ID, and the server is also saved under its name in your recent servers.

### Linux

- **Snow no longer stops your PC from shutting down or restarting.** After its window had been open once, you had to quit Snow first.
- **Games installed with Steam show up in Snow.** Click "Set up" once on a game's page and play it; nothing is downloaded again.
- **Venice Unleashed no longer asks you to activate Battlefield 3** when you start it in a new Wine prefix.
- **Battlelog opens in more browsers:** Helium, Vivaldi, Edge and any other Chromium browser that is your default.

### Logs

- **The log shows when Battlelog changes its list of your games,** and when "started playing" posts appear on your profile. Battlelog sometimes posts one for every game and expansion you own; the log helps us find out why.
- **Snow keeps its log after a restart,** so you can still send it when a problem came up earlier. With "Debug tools" on in Settings, the Logs page lists it as "Snow, saved". Sign-in data, passwords and email addresses are left out.

### Updating Snow

- **Snow opens from the tray again after updating itself.** When Snow started in the tray and installed an update before you had opened it, its window stayed closed or Snow crashed. It now restarts into the new version by itself while its window is closed, but never during a game, a download, a join or a cloud save upload.

## 0.2.0

### Chat

- **Chat with your friends in Snow.** Click a friend to write to them. It's EA's own chat, so your messages are stored at EA and show up on your other PCs too. Unread messages show as a number on the friends button, and a notification tells you about new ones.
- **Message players who aren't your friends.** Right-click a player in a server's player list, a battle report, the friends panel or the player search, or use Message on their profile. These chats are listed under "Other chats", where the ✕ closes one until that player writes again.
- **You decide who can write to you.** "Only friends can message me" in Settings hides messages from everyone else, except players you wrote to first. Blocked players are always hidden. While your status is Offline, chat is off.

### Friends

- **Friends are now a panel on the right side** instead of a small popup. The friends button shows or hides it, and Snow remembers that.
- **Search for players** by name in the friends panel, then add them, write to them or open their profile. Before, you had to type someone's exact EA ID and add them blindly.
- **Friend requests take less space,** with accept and decline right next to the name and the rest in the right-click menu.
- **Fold the sections of the friends panel,** such as Online, Other chats or Offline, with a click on their label.

### DLCs

- **No more "needs End Game" warning for maps that Battlefield 3 already has.** Since 1.6.0.1 the game includes every expansion, but Snow only noticed when it had installed, updated or repaired the game itself. With a copy from the EA app or Steam it still warned before joining and offered EA's old download, which the game would load instead of its newer files. If you installed a DLC that way, the game's page now offers to uninstall the old copy.
- **Battlefield 4's free DLCs show up for Steam copies.** Night Operations, Community Operations and Legacy Operations were missing on the game's page.
- **Joining from Battlelog right after Snow starts no longer asks to install DLCs you have.**
- **"Part of the game" no longer disappears** when the mouse is over a DLC that comes with the game.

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
