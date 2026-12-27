# The LSX server speaks the Origin SDK wire protocol, with the encryption the game announces

Status: Accepted

## Context
Facts about the protocol, checked against BF3, BF4, Hardline and BFV:
- A launched game connects to `127.0.0.1:<EALsxPort>`; Snow uses port 3216 and sets `EALsxPort=3216` in
  the game's environment. The server must be listening before launch.
- Frames are `<LSX>...</LSX>` XML terminated by a NUL byte. The Origin SDK needs byte-at-a-time reads.
- The server sends a challenge with a fresh random key per connection (16 random bytes as 32 lowercase hex
  characters, as the real client does), the game answers with a
  `ChallengeResponse` whose `response` must decrypt to that key; the server answers with its own
  encryption of the game's `key`. These first two frames are plaintext; every later frame is encrypted.
- All crypto is AES-ECB/PKCS7, hex on the wire. EA's hex parser ignores non-hex characters. The handshake
  uses a fixed key (bytes 0..15). These are reverse-engineered EA constants, not secrets of Snow's.
- The `ChallengeResponse` `version` says which stream encryption the game uses: `"2"` (e.g. BFH) uses the
  fixed key (seed 0); `"3"` (e.g. BF4) derives a per-session key from a seed made of the first two
  characters of the server's challenge answer (`(c0 << 8) | c1`).
- The per-session key comes from the MSVC `rand()` LCG (`seed = seed * 214013 + 2531011`,
  `rand = (seed >> 16) & 0xFFFF`): seed 7, then reseed with `rand() + seed`, then
  16 bytes of `rand()`.
- PGA Tour, Madden NFL 25 and Madden NFL 26 send that attribute twice, first empty and then with the value
  (`version="" version="3"`), which is not well-formed XML.
- The game announces its title on connect: a `ContentId` child of `ChallengeResponse`.

## Decision
- Requests are parsed as XML and dispatched on the request element's name, not by string splitting.
- A frame is the bytes up to the NUL terminator, decoded as UTF-8; only a BOM, NULs and whitespace around
  it are trimmed before `XDocument.Parse`, and the root must be `<LSX>`. An unparsable frame is logged.
  A frame that parses is never rewritten: an empty attribute is valid XML, and an empty `version` on the
  `ChallengeResponse` is treated like a missing one.
- Only a frame that does not parse is tried a second time, without empty attributes that are directly followed
  by one of the same name. Two attributes with different values stay an error, so nothing is guessed.
- Encrypted frames are UTF-8 both ways: the decrypted bytes are read as UTF-8, like the ones Snow encrypts, so a
  game's non-ASCII text (a German presence such as "Hauptmenü") arrives intact. The handshake key stays ASCII.
- A request whose handler throws is logged and left unanswered; the connection and the requests after it go on. A
  cancellation from the server stopping still ends it.
- The accept loop retries socket errors with a backoff (50 ms doubling to 2 s, reset on success) and logs
  them; any other exception stops the server and raises `AcceptLoopFailed`.
- The encryption is chosen from the handshake version alone, so there is no per-game "dialect" table; an
  unknown version closes the connection.
- The announced content id is kept for the connection and used to fetch that title's license and
  language, so no per-game table is needed.
- `Start` throws on a bind failure and leaves the server un-started, so the caller can decide not to
  launch and retry once the port is free.

## Consequences
- New titles work as long as they use LSX version 2 or 3.
- Byte-at-a-time reads are slow but match what the SDK expects; frames are small.

## Where
- `src/Snow.LocalServer/Lsx/LsxServer.cs` (`LsxServer`, `Start`, `HandleClientAsync`, `ReadAsync`, `ParseFrame`)
- `src/Snow.LocalServer/Lsx/LsxCipher.cs` (`LsxCipher`, `MakeKey`, `ParseHex`, `LegacyRand`)
- `src/Snow.Core/Battlelog/GameLauncher.cs` (sets `EALsxPort`)
