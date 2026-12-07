# Architecture decision records

Why Snow's code is the way it is. Each record holds one decision: its context, what was decided, the consequences, and where in the code it applies.

## Build

- [0001: Two analyzer rules are switched off where they don't fit](0001-build-analyzer-rule-exceptions.md)
- [0002: A small Windows bridge lets games under Wine reach Discord on Linux](0002-build-discord-ipc-bridge.md)
- [0003: Formatting is culture-explicit everywhere, with System.Globalization imported globally](0003-build-invariant-culture-formatting.md)
- [0004: Linux needs net.ipv4.ping_group_range open so games under Wine can show their ping](0004-build-linux-ping-group-range.md)
- [0005: Code has no comments; decisions live in ADRs](0005-build-no-comments.md)
- [0006: Every version tag builds a release; the tag sets Snow's version](0006-build-release-pipeline.md)

## Core

- [0007: Accounts are stored one file each, encrypted with DPAPI on Windows and owner-only elsewhere, written atomically](0007-core-account-storage.md)
- [0008: Battlelog opens in a Snow-owned browser profile that reports Windows](0008-core-battlelog-browser-on-linux.md)
- [0009: Joining a server follows Battlelog's own launcher flow, driven from the EA login](0009-core-battlelog-join-flow.md)
- [0010: The player's current server is read from Battlelog's own presence on the profile page](0010-core-battlelog-presence-from-profile.md)
- [0011: A Battlelog session is minted from the EA access token through Battlelog's own SSO client](0011-core-battlelog-session-via-sso.md)
- [0012: Cloud saves follow EA's saveFileCriteria and a three-way MD5 comparison](0012-core-cloud-save-rules-and-sync.md)
- [0013: Games are launched directly with the EA app's environment variables, without the EA app](0013-core-direct-game-launch-environment.md)
- [0014: Discord Rich Presence talks Discord's local IPC directly](0014-core-discord-rich-presence-ipc.md)
- [0015: Game auth codes and the OOA launch token are minted from the access token at EA's authorize endpoint](0015-core-ea-auth-codes-and-launch-tokens.md)
- [0016: Sign-in uses EA's JUNO desktop client with a qrc: redirect bridged to a loopback listener](0016-core-ea-sign-in-uses-the-juno-client.md)
- [0017: A game's language is its registry Locale, passed on at launch](0017-core-game-language-from-registry-locale.md)
- [0018: Running games are found through /proc, considering only Wine processes](0018-core-game-processes-under-wine.md)
- [0019: On Linux, games run in their own session with output to a per-game log](0019-core-games-run-detached-from-snow.md)
- [0020: A game session is watched through its snowroller state pipe and its process](0020-core-game-state-from-snowroller-pipe.md)
- [0021: Installs are found from EA's install-check path, the registry, and the DiP manifest](0021-core-install-detection.md)
- [0022: Snow records installed builds, DLC builds and languages in the game's __Installer folder](0022-core-installed-build-records.md)
- [0023: Games are resolved from EA's catalog, seeded by a short alias list](0023-core-known-games-and-catalog-derived-profiles.md)
- [0024: The pc_sign device signature is built locally from hardware ids and HMAC-signed with EA's keys](0024-core-pc-sign-device-signature.md)
- [0025: Game registry keys are read in both views, from Wine's registry file when fast and from Wine itself when fresh](0025-core-registry-access-windows-and-wine.md)
- [0026: One shared HTTP client is tuned for large CDN downloads](0026-core-shared-http-client-for-downloads.md)
- [0027: snow:// links and URL-scheme registration](0027-core-snow-deep-links.md)
- [0028: Venice Unleashed is installed from its portable zip and run with Wine-specific fixes](0028-core-venice-unleashed-install-and-launch.md)
- [0029: Games run through a configurable Wine, Proton or umu runner in a Snow-owned prefix](0029-core-wine-runners-and-prefix.md)
- [0117: Switching a game's runner keeps the game findable; Proton prefixes link pfx to themselves; Steam launch is Windows-only in the app](0117-core-switching-a-games-runner.md)
- [0120: On Linux games go to ~/Games/Snow and prefixes to ~/Games/Snow/Prefixes; Install asks where first](0120-core-games-folder-layout-and-install-dialog.md)
- [0122: Changing the Wine setup asks first and can set the games up; a game not set up in its prefix says so](0122-core-changing-the-wine-setup-asks-and-sets-games-up.md)
- [0123: Battlelog shows you online or offline the way Snow's presence says](0123-core-battlelog-presence-follows-snows.md)
- [0129: On Linux, games Heroic or Lutris installed are offered as copies; their prefixes are not used](0129-core-games-from-heroic-and-lutris.md)

## Activation

- [0030: Licenses and GameTokens are requested live from EA's OOA license endpoint](0030-activation-license-server-requests.md)
- [0031: OOA licenses are stored as EA's .dlf files, byte for byte as the server sent them](0031-activation-ooa-license-file-format.md)
- [0032: The OOA machine hash is reproduced exactly, per OOA version, from the game's own view of the machine](0032-activation-ooa-machine-hash.md)
- [0033: Licenses with a GameToken are remembered outside the Wine prefix and reused](0033-activation-remember-gametoken-licenses.md)
- [0034: Offline activation is its own project, separate from downloading and installing](0034-activation-separate-project.md)

## Content

- [0035: Battlelog's server browser is read only with unfiltered requests, and its shuffled pages are merged by GUID](0035-content-battlelog-server-browser.md)
- [0036: bflist.io is the source for live server details and the only list of Venice Unleashed servers](0036-content-bflist-server-api.md)
- [0037: One token-bucket speed cap is shared by every download in the process, applied on the wire](0037-content-download-speed-cap.md)
- [0038: Friends, player lookups and avatars use free-form SAL queries and EA's identity service](0038-content-friends-over-sal.md)
- [0039: Downloads leave out unused languages using the game's installerdata.xml locale rules](0039-content-language-filtered-downloads.md)
- [0040: Ownership comes from three SAL sources, and game metadata from EA's legacy catalog instead of hardcoded profiles](0040-content-ownership-and-catalog-sources.md)
- [0041: Snow sets up PunkBuster itself with EvenBalance's pbsvc and pbsetup, writing pbsetup's game list directly](0041-content-punkbuster-setup.md)
- [0042: Games are downloaded entry by entry from EA's CDN ZIP with HTTP range requests, CRC-checked and resumed by file size](0042-content-ranged-zip-downloads.md)
- [0043: Presence goes over EA's RTM service, spoken directly with a hand-written protobuf codec](0043-content-rtm-presence-protocol.md)
- [0044: A downloaded game is registered by running its own touchup installer from installerdata.xml](0044-content-run-the-games-own-touchup.md)
- [0108: Presence goes over EA's gRPC presence service, not RTM](0108-content-presence-over-eadp-presence-service.md)
- [0045: SAL queries go as persisted-query GETs with a full-text POST fallback; Snow's own queries are free-form POSTs](0045-content-sal-graphql-persisted-queries.md)
- [0046: Game acquisition lives in Snow.Content, apart from Snow.Core](0046-content-separate-acquisition-project.md)
- [0110: EA Play games come from the owned list with ownership VAULT and are blocked once the membership ends](0110-content-ea-play-vault-games.md)
- [0115: The EA Play catalog comes from SAL's gameSearch and games queries; adding a game uses grantEntitlement with the offer id](0115-content-ea-play-catalog-and-grant.md)

## Local server

- [0047: The :4219 game-state stream reports only changed states, in Battlelog's tab-delimited grammar](0047-localserver-battlelog-game-state-stream.md)
- [0048: The Battlelog launcher on 3215/4219 answers Battlelog only, with canned responses and live play state](0048-localserver-battlelog-launcher-http.md)
- [0049: Snow.LocalServer stands in for the EA app's local servers](0049-localserver-ea-app-stand-in.md)
- [0050: The registered Origin client path is pointed at conhost.exe while Snow serves games](0050-localserver-ea-client-redirect.md)
- [0051: The LSX server speaks the Origin SDK wire protocol, with the encryption the game announces](0051-localserver-lsx-protocol-and-crypto.md)
- [0052: LSX answers are built in code from Origin's recorded answers, with account data fetched live](0052-localserver-lsx-responses.md)
- [0053: Snow's website reads Battlelog data through /snow/ on the local 3215 port](0053-localserver-site-api-on-3215.md)
- [0104: LSX answers the way the current EA app does](0104-lsx-answers-like-the-ea-app.md)
- [0116: Under Wine, Battlelog's game states follow the game's own LSX connection and presence, with timers only as fallback](0116-localserver-wine-game-states-from-real-signals.md)
- [0119: Under Wine, a relay inside the prefix reads the game's snowroller pipe and Battlelog gets the real states](0119-localserver-state-pipe-relay-under-wine.md)
- [0134: Live scoreboards come from the plugin's BF3 query and from Keeper, in Snow and optionally on Battlelog](0134-localserver-bf3-live-scoreboard.md)
- [0135: The app installs itself on its first start](0135-app-installs-itself-on-first-start.md)
- [0136: Errors go to a log file with their full details](0136-errors-go-to-a-log-file.md)
- [0137: Server passwords are remembered](0137-server-passwords-are-remembered.md)

## App services

- [0132: State files are written through a temporary file and a rename](0132-app-state-files-are-written-atomically.md)
- [0054: Snow answers Battlelog's local launcher ports and coalesces Battlelog's repeated launch requests](0054-app-battlelog-launcher-and-site-api.md)
- [0055: Cloud saves use EA's cloud sync service the way the EA app does, and never lose a local file](0055-app-cloud-saves-follow-ea-cloud-sync.md)
- [0056: Desktop helpers pass user text to scripts through environment variables, never as script](0056-app-desktop-integration-without-script-injection.md)
- [0057: Discord Rich Presence runs under Discord's own game applications, and Wine games reach Discord through a bridge](0057-app-discord-bridge-and-rich-presence.md)
- [0058: The server you play on is found from Battlelog, bflist.io and VU's console when the game does not say](0058-app-finding-the-players-server.md)
- [0059: Friends' presence and whereabouts come from EA presence first, then Battlelog, then bflist.io](0059-app-friends-presence-and-location.md)
- [0060: Games are resolved from owned entitlements and EA's catalog, cached for offline launches](0060-app-game-resolution-and-offer-ids.md)
- [0061: BF4's Battlelog avatars are restored by an opt-in local Gravatar relay on port 80](0061-app-gravatar-relay-for-bf4.md)
- [0062: A second snow hands its work to the running host over a user-only pipe, and shared state lives in files](0062-app-host-control-and-shared-state.md)
- [0063: Installs, updates and repairs trust CRCs over sizes and never re-run a registered game's touchup](0063-app-install-update-and-repair.md)
- [0064: Snow serves LSX in place of the EA app and stubs the EA client path while games run](0064-app-lsx-and-ea-client-stub.md)
- [0065: OOA licenses are keyed to this machine and an existing valid license is kept](0065-app-ooa-license-keying.md)
- [0066: Snow updates itself from GitHub releases, checked by SHA-256 and swapped in by rename](0066-app-self-update-from-github-releases.md)
- [0067: The server browser merges bflist.io with Battlelog's list and never touches Battlelog's saved filter](0067-app-server-browser-merges-bflist-and-battlelog.md)
- [0068: Sign-in goes through EA's web page and a qrc:// link handed back to Snow](0068-app-sign-in-through-the-browser.md)
- [0069: System changes games need on Linux are made through pkexec; Snow itself never runs as root](0069-app-system-changes-through-pkexec.md)
- [0070: Uninstall runs EA's own Cleanup.exe first; moving a game rewrites every registry value naming its folder](0070-app-uninstall-and-move-like-the-ea-app.md)
- [0071: Joining a VU server hands the link to the running VU the way VU's website does](0071-app-venice-unleashed-handover.md)
- [0100: Launch Steam copies through Steam, by a setting](0100-app-launch-steam-copies-through-steam.md)
- [0103: Snow pauses EA requests after EA's network blocks it](0103-pause-ea-requests-after-a-block.md)
- [0105: Game lookups use the cache first; update checks run once a day](0105-cache-first-game-lookups.md)
- [0106: Snow archives battle reports on disk](0106-archive-battle-reports.md)
- [0107: Battle reports show your stats, a headshot estimate and averages](0107-battle-report-player-stats.md)
- [0109: Friends' avatars are kept and refreshed; others are dropped after a week](0109-friend-avatars-kept-others-dropped.md)
- [0113: Test builds update to the final release and download their app by their full tag](0113-self-update-and-test-builds.md)
- [0114: Early start: download a game's required chunks first and unlock Play once they are on disk (Deferred)](0114-app-early-start-while-downloading.md)
- [0127: Venice Unleashed is followed as VU, never as BF3, and its server comes from bflist.io](0127-app-venice-unleashed-is-followed-as-vu.md)

## CLI

- [0072: `snow activate` takes the content id and install folder from EA's catalog, and can check the machine hash against a real license](0072-cli-activation-command.md)
- [0073: The CLI opens Battlelog signed in through a one-time SSO address and serves Battlelog's local launcher](0073-cli-battlelog-from-the-terminal.md)
- [0074: CLI commands are entries in one ordered table, matched by name and an optional argument condition](0074-cli-command-table.md)
- [0075: The CLI hands long-running work to a running Snow host when there is one](0075-cli-hand-work-to-running-host.md)
- [0076: Snow installs itself as one per-user executable and keeps the snow:// handler pointed at the installed copy](0076-cli-install-and-link-handlers.md)
- [0077: How the CLI starts games: BF3's Battlelog modes, suspended starts, Steam copies, VU and joins](0077-cli-launch-and-join-modes.md)
- [0078: Snow's console output never contains tokens or signed URLs](0078-cli-no-secrets-in-output.md)
- [0079: Ctrl+C, SIGHUP and SIGTERM cancel the command instead of ending the process](0079-cli-signals-cancel-for-clean-shutdown.md)
- [0080: Snow never installs system packages, and runs its own admin steps through sudo or a UAC prompt](0080-cli-system-changes-need-explicit-elevation.md)
- [0102: Snow takes the link2ea:// and steam2ea:// handlers](0102-cli-take-link2ea-from-the-ea-app.md)
- [0112: CLI command names follow one scheme; old names stay as hidden aliases; help comes from the command table](0112-cli-command-names-and-aliases.md)
- [0126: The CLI leaves out ™ and ® where the Windows console can't print them](0126-cli-no-trademark-signs-on-windows-consoles.md)

## Desktop app

- [0081: The library spans every signed-in account, and the owning account is made active before a game is used](0081-gui-accounts-and-game-owners.md)
- [0082: The app runs Snow's host itself, or hands its work to a running `snow serve`](0082-gui-app-runs-the-host.md)
- [0083: The UI works around Avalonia's command, popup and clipping behavior in fixed ways](0083-gui-avalonia-ui-constraints.md)
- [0084: Player pictures come from EA, then Gravatar, are fetched once and only when shown](0084-gui-avatars.md)
- [0085: Map banners, rank icons and DLC art come from fixed CDN addresses and are kept on disk](0085-gui-battlelog-and-store-artwork.md)
- [0086: DLCs are cached per game, and a join checks the map's DLC pack first](0086-gui-dlc-cache-and-map-dlc-check.md)
- [0087: A game's language is written into the game itself when picked; missing ones download first](0087-gui-game-language.md)
- [0088: Joins run through a join card that follows each step, with checks before anything starts](0088-gui-joining-servers.md)
- [0089: The library shows the last run's copy at once and refreshes from EA in the background](0089-gui-library-loading.md)
- [0090: One-time system changes on Linux are offered, asked for once, and can be undone](0090-gui-linux-system-fixes.md)
- [0091: Battlelog links open in Snow's Battlelog browser; folders open as one argument without a trailing separator](0091-gui-opening-links-and-folders.md)
- [0092: The server browser merges bflist.io with Battlelog and keeps the last good list](0092-gui-server-list-sources.md)
- [0093: One app per user, living in the tray, also receives EA's sign-in callback](0093-gui-single-instance-tray-and-sign-in-callback.md)
- [0096: Server filters are a per-game panel beside the list, matched by one pure function](0096-gui-server-filter-panel.md)
- [0097: Battle reports get their own page and a short list on each game page; details load only when opened](0097-gui-battle-reports.md)
- [0101: Any EA player's friends and games, as far as their privacy settings share them](0101-gui-player-profiles.md)
- [0111: Popups say what happened in plain words, with the game, map or friend; Snow's own chatter goes to the Logs page; Play turns into Stop](0111-gui-quiet-toasts-logs-and-closing-games.md)
- [0098: EA Anti-Cheat games are launched with Explorer as their parent process](0098-core-eaac-launch-under-explorer.md)
- [0121: The library can show the EA Play games not added yet; adding one is a separate click before Install](0121-gui-ea-play-catalog-in-the-library.md)
- [0124: BF3's and Hardline's main button opens Battlelog and Campaign is in their menu, BF4 offers Campaign too; BF3's install and repair include Venice Unleashed](0124-gui-battlelog-games-play-menu-campaign-and-vu.md)
- [0125: A game page can add a desktop shortcut, an app menu entry or a Steam shortcut that starts the game through Snow](0125-app-desktop-and-steam-shortcuts.md)
- [0130: A game page without servers, battles or DLC shows its settings as cards across the page](0130-gui-game-page-settings-fill-the-page.md)
- [0131: Friends join a Battlefield 3, 4 or Hardline server through Discord's own invites](0131-app-discord-invites.md)
- [0133: Work the desktop app starts without waiting reports its failures](0133-gui-background-work-reports-failures.md)

## Website

- [0118: The website asks the visitor's Snow first, then bflist.io, then gametools.network](0118-website-server-data-sources.md)

## Tests

- [0094: Tests never touch the real machine: fake registry, fake Wine, temp folders](0094-tests-isolated-from-the-machine.md)
- [0095: Parser tests use real data captured from EA, Battlelog, bflist and Wine](0095-tests-real-captured-fixtures.md)
- [0128: Tests run on Windows and Linux; Linux-only tests are skipped on Windows](0128-tests-run-on-windows-and-linux.md)
