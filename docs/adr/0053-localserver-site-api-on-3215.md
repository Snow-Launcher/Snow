# Snow's website reads Battlelog data through /snow/ on the local 3215 port

Status: Accepted

## Context
Snow's website needs data only a signed-in Snow can get (Battlelog's complete server list) and has no
server of its own. Browsers block cross-origin reads unless the server echoes the page's origin, and
Chrome sends a preflight with `Access-Control-Request-Private-Network: true` when a public page asks a
private address such as 127.0.0.1; it needs `Access-Control-Allow-Private-Network: true` in reply.

## Decision
- Requests to `/snow/...` on `:3215` go to the host's `SiteApi` callback (path and query in, status code
  and JSON out).
- Only origins accepted by `IsSiteOrigin` are served. Their origin is echoed in
  `Access-Control-Allow-Origin` (with `Vary: Origin`), so that page and no other can read the answer.
- Only `GET` is allowed. `OPTIONS` preflights get `Access-Control-Allow-Methods: GET`, the private-network
  allowance when asked, and `Access-Control-Max-Age: 600`; other origins get 403.

## Consequences
- The site works only while Snow runs on the visitor's PC.
- The data exposed is read-only and limited to allowed origins.

## Where
- `src/Snow.LocalServer/Battlelog/BattlelogServer.cs` (`SiteApi`, `IsSiteOrigin`, `HandleSiteAsync`)
