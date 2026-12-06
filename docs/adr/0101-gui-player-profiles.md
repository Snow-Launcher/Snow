# Any EA player's friends and games, as far as their privacy settings share them

Status: Accepted

## Context
EA's SAL `playerByPd` answers for any player, not just friends, with `friends`, `mutualFriends` and
`ownedGameProducts`. What comes back depends on the player's EA privacy settings: of five non-friends checked on
2026-12-02, two showed friends and games and three showed nothing at all, with no way to tell "hidden" from "none".
`ownedGameProducts.totalCount` counts duplicate entitlements (50 for 30 different offers); every page size returns the
same 30. About a third of the offers have no store product (`product: null`): add-ons, betas and entitlements such as
"Battlefield 3 Veteran". Purchases on Steam or Epic never show for another player (they don't for the signed-in
player either; Snow finds those through `sdkEntitlements`, which only works for oneself). Playtime (`recentGames`) is
only available for `me`.

## Decision
- `PlayerProfileService` reads the profile, all friends (pages of 100) and all owned offers, removes duplicates and
  names and sorts every offer through the legacy catalog: `FullGame` without "Beta/Trial/Alpha/Playtest" is a game,
  `Addon`/`Expansion` an add-on, everything else a beta or extra. An add-on whose master title matches none of the
  player's games is marked as "its game isn't on their EA account", the only hint of a game bought in another store.
- A player page in the app (no rail icon) opens from "Friends and games" in the Friends menu, the server scoreboard
  and the battle report scoreboard. It shows covers (local art first, else EA's pack art, cached in
  `Snow/covers`), marks games the user owns too, lists add-ons, betas and friends; a friend opens their page, and Back
  walks back through the players visited before returning to the previous page. Empty lists say they may be hidden.
- `snow player <name>` prints the same.

## Consequences
- Opening a player costs three to five SAL requests plus one cover request per game not seen before.
- The scoreboards look players up by their EA name (the account name when Battlelog has one), so a soldier name
  that differs from the EA name finds no player.

## Where
- `src/Snow.Content/Social/PlayerProfileService.cs`, `FriendsHub.GetProfileAsync` / `FindPlayerAsync`
- `src/Snow.Gui/ViewModels/PlayerViewModel.cs`, `src/Snow.Gui/Views/PlayerView.axaml`, `src/Snow.Gui/Services/GameCoverStore.cs`
- `FriendsCommands.PlayerAsync` (`snow player`)
