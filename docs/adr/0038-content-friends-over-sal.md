# Friends, player lookups and avatars use free-form SAL queries and EA's identity service

Status: Accepted

## Context
EA's friends features are reachable through the SAL gateway with free-form queries (no persisted-query hash), using the
field names the EA app's own queries use. Online status is not part of SAL; it comes over RTM (see the RTM ADR).
Facts observed from EA:
- In the friends query, pending requests and blocked players come with the first page only.
- Some accounts have a placeholder display name of 16 hex digits (e.g. `2fd87feaabc1b559`) with their real name only
  in the nickname; a few have no name at all. Some friends come without a usable name in the list, although
  `playerByPd` returns their nickname when asked for that player alone.
- EA's player search leaves the signed-in player out of its results.
- Friend actions are the mutations `friendInvitationSend`, `friendInvitationAccept`, `friendInvitationReject`,
  `friendInvitationCancel`, `friendRemove`, `playerBlockByPd` and `playerUnblockByPd`.
- EA's player search (SAL players) can come back empty for every name. The identity service
  `https://gateway.ea.com/proxy/identity/personas?namespaceName=cem_ea_id&displayName=<EA ID>` still finds a player by
  exact EA ID (any case), whatever their profile visibility, answering
  `{"personas":{"persona":[{"pidId":..., "displayName":..., ...}]}}`. It answers 429 when lookups are throttled.
- `playerByPd` returns avatars in sizes large, medium and small; EA keeps small up to 40 px and medium up to 208 px.

## Decision
- `FriendsService` reads all friend pages, takes requests and blocked players from the first, and fills missing names
  with one `playerByPd` query per batch using GraphQL aliases (`u0: playerByPd(...)`). `BestName` prefers a real
  display name, then the nickname, then the pd. The user's own picture comes from a `playerByPd` lookup of their pd.
- `EaIdentity.FindByEaIdAsync` resolves an exact EA ID to a pd, and throws on 429 so "throttled" is not mistaken for
  "no such player".
- `AvatarCache` keeps one file per player and size class under `LocalApplicationData/Snow/avatars`, picks the
  smallest image at least as wide as asked (else the largest), shares a download between concurrent asks, skips the
  lookup when the URL is already known from the friend list, and does not remember failures. Games get these files
  through LSX `QueryImage`.

## Consequences
- Friend features break if EA renames fields the EA app uses; there is no schema to check against (introspection is off).
- Avatars are not refreshed once cached (see the issue).

## Where
- `src/Snow.Content/Social/FriendsService.cs` (`GetAsync`, `FillNamesAsync`, `GetMeAsync`, `BestName`)
- `src/Snow.Content/Social/EaIdentity.cs` (`FindByEaIdAsync`, `Read`)
- `src/Snow.Content/Social/AvatarCache.cs` (`GetAsync`, `SizeClass`, `Pick`)
