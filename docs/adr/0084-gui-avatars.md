# Player pictures come from EA, then Gravatar, are fetched once and only when shown

Status: Accepted

## Context
EA serves a default picture (a gray smiley) to everyone without their own, and some accounts have a flat one-color
picture (often all black); neither shows anyone. Battlelog keeps a Gravatar hash per player, but finding it means
loading the player's Battlelog profile, which takes 4-6 s; EA's player search takes about 0.5 s. Panels and
scoreboards are rebuilt often and can list hundreds of players.

## Decision
- `AvatarStore` asks for the EA picture at 208x208 (the `416x416` in EA's URL is replaced). The EA default is
  recognized by its SHA-256 (`d76c293b...63e7`); a picture whose sampled pixels (a 24x24 grid) all stay within a
  summed RGB difference of 24 of the first pixel counts as flat. Both are treated as no picture.
- Only then is the Gravatar asked: `https://secure.gravatar.com/avatar/{md5}?s=208&d=404`, which answers 404 when the
  address has none. The Gravatar hash is looked up only when it is not already known.
- Each result is kept on disk under `%LocalAppData%/Snow/avatars/app-v2`: the picture as `.img`, or a `.none` marker
  that is honored for a day. Only a definite "no picture" (EA's default or a flat picture, Gravatar's 404) writes the
  marker; a network error or another status keeps nothing, and the next view of that player asks again. At most 6
  fetches run at once. The fetching and keeping is `ImageCache`, shared with map banners and rank icons.
- The older `avatars/app` folder could hold flat pictures; it is deleted once at start instead of checking every
  kept picture.
- Friends' Gravatar hashes come from one Battlelog request; scoreboard players' from Battlelog's player list of the
  server (one request for all), and the player's own profile only for someone that list lacks.
- Pictures load when first shown (`AvatarView.Load`), a scoreboard player's when the pointer rests 250 ms on the row,
  so passing over the scoreboard loads nothing. One `AvatarView` per player is kept for the run.
- Players are looked up in EA's search by exact name: the soldier name is the EA name in these games, VU included.
- Until a picture is there, colored initials show; the color is derived from the name.
- Games get the same rule. When a game asks for a friend's picture over LSX (`QueryImage`), `AvatarCache` checks the EA
  picture for EA's default and, in the app, for a flat picture (`AvatarStore.NotFlat`, handed in through
  `HostOptions.ShowsSomeone`; the CLI host knows only the default by its hash). Then it asks the friend's Gravatar, whose
  hash comes from Battlelog's friends list (`FriendGravatars`, read at most every 30 min). The game's cache moved to
  `avatars/game`, so flat pictures kept before are not served again. A game shows a new picture after it restarts.
- Pictures (208 px, drawn at 24-44 px) are drawn with high-quality interpolation set on the control itself, because
  popups such as the friends panel do not inherit the window's setting.

## Consequences
- A picture costs one request ever; a player without one is asked again after a day.
- Initials show first, sometimes for seconds.

## Where
- `src/Snow.Gui/Services/AvatarStore.cs` (`AvatarStore`), `src/Snow.Gui/Services/ImageCache.cs` (`ImageCache`)
- `src/Snow.Gui/ViewModels/AvatarView.cs` (`AvatarView`)
- `src/Snow.Gui/Controls/Avatar.cs` (`Avatar`)
- `src/Snow.Gui/ViewModels/FriendsViewModel.cs`, `src/Snow.Gui/ViewModels/ServersViewModel.Details.cs` (avatar lookups)
- `src/Snow.Gui/Views/ServersView.axaml.cs` (`OnPlayerRowEntered`)
