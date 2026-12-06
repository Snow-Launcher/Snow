# SAL queries go as persisted-query GETs with a full-text POST fallback; Snow's own queries are free-form POSTs

Status: Accepted

## Context
EA's Service Aggregation Layer (SAL) is a GraphQL gateway at `https://service-aggregation-layer.juno.ea.com/graphql`,
called with the account's JUNO access token (a JWS) as a Bearer token. The EA app uses Apollo persisted queries: a
GET that carries only `operationName`, the variables and `extensions={"persistedQuery":{"version":1,"sha256Hash":...}}`,
where the hash is the sha256 of the exact query text. By default this GET is the only shape the gateway accepts for
EA's registered operations. When the gateway does not know a hash it does not answer `PersistedQueryNotFound`; it
answers with a generic "Graphql validation error".

The gateway also accepts a plain POST of `{query, variables}` with no hash for any valid query; only a hashed query has
to be one EA registered. Introspection is disabled, so field names have to be taken from queries the EA app sends.

Several resolvers reject extra variables with an `INTERNAL_SERVER_ERROR` (HTTP 500):
- `getPreloadedOwnedGames` accepts only a minimal variable set; adding `locale`, `next`, `storefronts` or
  `entitlementEnabled`, or any paging variable, makes it fail.
- `getLegacyCatalogDefs` fails on some extra variables in the same way; `locale` is only safe when explicitly needed.
- Some offers only return a name when a locale is sent, and that locale must be `en`; `en_US` is rejected there.
- `me.addonSearch` ignores its offer-id filter.

## Decision
- The query documents for EA's operations are embedded resources (`Graphql/*.gql`) and served byte for byte by
  `PersistedQueries.Load`, so their sha256 stays the one EA safelists. Reformatting one of these files breaks it.
- `SalGraphQlClient.QueryAsync` first sends the persisted-query GET. On any GET failure it retries once as a POST of the
  full query plus the same hash (automatic persisted queries), as the EA app does, because the gateway does not say
  "unknown hash" in a distinguishable way.
- `SalGraphQlClient.RawQueryAsync` sends free-form queries as a plain POST without a hash. Snow uses this for its own
  queries (friends, players) and for the `snow sal` command.
- Variables are kept minimal per operation: `getPreloadedOwnedGames` gets only `limit`, `isMac`, `type` and
  `platforms`; `getLegacyCatalogDefs` gets `offerIds`, plus `locale` only when the caller asks for one; the catalog
  name lookup for other-store games retries with locale `en`.
- `AddonOffers` filters `me.addonSearch` results by offer id on Snow's side and caches each master title's offers
  for ten minutes, since a game asks for its offers in several batches.

## Consequences
- Editing a `.gql` file is a protocol change: its hash changes and EA may reject it.
- The owned-games list cannot be paged (see the issue about the 1000-item limit).
- A failing GET costs a second request before a real error is reported.

## Where
- `src/Snow.Content/Library/SalGraphQlClient.cs` (`QueryAsync`, `RawQueryAsync`, `SendAsync`)
- `src/Snow.Content/Library/PersistedQueries.cs` (`Load`)
- `src/Snow.Content/Snow.Content.csproj` (`EmbeddedResource Graphql\*.gql`)
- `src/Snow.Content/Library/EntitlementService.cs` (`QueryAsync` variables)
- `src/Snow.Content/Library/ContentService.cs` (`GetLegacyCatalogRawAsync`)
- `src/Snow.Content/Library/AddonOffers.cs` (`GetAsync`)
- `src/Snow.Content/Library/OtherStoreGames.cs` (catalog name lookup)
- `src/Snow.Cli/Commands/LibraryCommands.cs` (`SalCommandAsync`)
