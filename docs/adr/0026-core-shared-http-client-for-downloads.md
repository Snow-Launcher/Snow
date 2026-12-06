# One shared HTTP client is tuned for large CDN downloads

Status: Accepted

## Context
Game files are ZIP data that must arrive byte-for-byte; files can be many GB and are read as streams.

## Decision
`SnowHttp.Create` uses `SocketsHttpHandler` with a 20 s connect timeout, 5 min pooled connection lifetime, 64
connections per server, no automatic decompression (ZIP data must arrive raw), and no overall request timeout: big
bodies are bounded by per-read timeouts and the connect timeout instead. It lives in Core so both the download
pipeline and offline activation (license fetch) use it.

## Where
- `src/Snow.Core/Net/SnowHttp.cs` (`SnowHttp.Create`)
