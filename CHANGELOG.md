# Changelog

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
