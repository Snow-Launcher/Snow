# Parser tests use real data captured from EA, Battlelog, bflist and Wine

Status: Accepted

## Context
Snow parses formats nobody documents: EA's catalog and install metadata, presence notifications, Battlelog and
bflist server pages, Wine's registry files and `wmic` output, cloud-save rules. Hand-written inputs tend to
match the parser's assumptions rather than what the services really send.

## Decision
Test inputs are real samples, trimmed but not reshaped:
- PKCE: the test vector from RFC 7636, appendix B (`AuthTests`).
- Presence: real `CreatePresenceSession` and `ConnectToPresenceSession` answers: a friend online in the EA
  app, a friend offline, and an away session playing a game (`PresenceMessagesTests`).
- Battlelog: a BF4 server's show page (preset, tick rate, FairFight and settings, as numbers or strings)
  (`ServerBrowserTests`).
- bflist: a BF3 server from bflist.io's v2 documentation, and a Venice Unleashed server as bflist sends it
  (no ranked/PunkBuster fields, no players on an empty server) (`BflistClientTests`).
- EA catalog: real `getLegacyCatalogDefs` install-check values (BF3 has a `\` before the exe, BF4/BFH do
  not) and real lines from Battlefield 2042's `InstallLog.txt` (`InstallCheckOverrideTests`); real catalog
  names and store slugs of Steam-owned games (`OtherStoreGamesTests`).
- Locale filters: BF4 and The Sims 4 name the files of each language; BF3 and Hardline name what to leave
  out (`LocaleFilterTests`).
- Install manifests: the `installerdata.xml` files of ten games that players shared publicly (Jade Empire, Dragon Age:
  Origins, Dragon Age II, Mass Effect 3, Crysis 2, Crysis Warhead, Dead Space 2 and 3, Medal of Honor, Mirror's Edge),
  byte for byte except Mass Effect 3, whose 34,000 `<exclude>` lines are cut to 25 per language; plus excerpts of
  BF1, BF3, BF4, 2042, Hardline and The Sims 4 (long name, EULA, file-chunk and filter lists shortened). They cover
  DiP 4.0 and the older 1.0 to 3.0 formats, UTF-8 and UTF-16 with a byte order mark, CRLF, and a leading comment. They
  are files under `tests/Snow.Core.Tests/Fixtures/Manifests`, copied to the test output and kept byte-exact
  (`-text` in `.gitattributes`) (`InstallerManifestTests`).
- Friends: real shapes from the friends list (a normal name, a 16-hex placeholder with the name in the
  nickname, an account with no name) (`FriendsServiceTests`).
- Wine: a `system.reg` shaped like a real prefix's (escaped key path, `#time` lines, typed values), and
  real `wine wmic` output (CRLF, values with spaces, columns padded to the header) (`WineTests`).
- Cloud saves: checksums are MD5 because EA's cloud sync uses MD5 (CA5351 is suppressed there)
  (`CloudSavePartsTests`).

## Consequences
- A test failure after an EA change points at the real format, not at an invented one.
- New parsers should come with a captured sample.

## Where
- `tests/Snow.Core.Tests/AuthTests.cs`, `RtmMessagesTests.cs`, `ServerBrowserTests.cs`, `BflistClientTests.cs`,
  `InstallCheckOverrideTests.cs`, `OtherStoreGamesTests.cs`, `LocaleFilterTests.cs`, `FriendsServiceTests.cs`,
  `WineTests.cs`, `CloudSavePartsTests.cs`, `InstallerManifestTests.cs`
- `tests/Snow.Core.Tests/Fixtures/Manifests/`
