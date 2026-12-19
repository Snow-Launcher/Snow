# BF3's and Hardline's main button opens Battlelog and Campaign is in their menu, BF4 offers Campaign too; BF3's install and repair include Venice Unleashed

Status: Accepted

## Context
Play starts a game's exe directly. For BF3, BF4 and Hardline that reaches no campaign: their campaigns start through
Battlelog, which hands the game a state command (`State_ResumeCampaign`, game type SP = 2 in Battlelog's launcher code,
the same for all three games). Snow could already do this for BF3 in the CLI (`snow launch bf3`); the app's Play ran the bare exe, which for
BF3 and Hardline only opens Battlelog. Venice Unleashed runs on BF3's files but had to be installed separately from the Play menu.

## Decision
- BF3 and Hardline have no plain Play: a bare start only bounces to Battlelog. In the app their big button and the
  library tile's play icon read and do "Battlelog" (Battlelog opened signed in, where multiplayer starts as before),
  and the arrow menu offers Campaign (for BF3 also Co-op and Venice Unleashed). Campaign asks Battlelog for the SP
  state command and starts the game with it (`BattlelogJoiner.PlaySoloAsync`). `snow launch`, the tray and
  `snow://launch` links still start the campaign (`AppHost.LaunchAsync`, `LaunchService.StartsThroughBattlelog`),
  since Battlelog itself uses those links to start the game; `snow launch <game> --raw` starts the bare exe. Launch
  profiles apply to the campaign start.
- BF4 ships its own launcher (`BFLauncher.exe`), which a bare start opens and which reaches the campaign and
  multiplayer itself, so BF4's Play stays the bare start. Its Play menu offers Campaign to skip that launcher, and the
  CLI has `snow launch bf4 --campaign`.
- BF4 and Hardline get the same LSX, EA client stub and GameToken backup a server join gets; BF3 needs none of them.
  The host command is `solo` with the game and profile; `bf3` is still accepted.
- BF4's menu offers Campaign and Battlelog (opened signed in).
- When Snow's status is Offline, or Battlelog can't be reached, the campaign starts with `-webMode SPOFFLINE`
  instead: the game's own offline single-player mode, which needs no Battlelog command or auth code, only a valid
  license on disk. All three reach their front end that way (2026-12-05; BF3 only after `snow activate bf3` wrote a
  license for the active account and this PC). Progress made there doesn't reach Battlelog, so the online start stays
  the default; there is no separate menu entry for it. Co-op has no offline start.
- BF3's Play menu offers Co-op: a popup picks the mission ("Any mission" by default, or one of the six by
  name) and the difficulty (Normal by default), then Snow joins a public co-op match through Battlelog, as
  `snow launch bf3 --coop` does. Picking any Play menu item closes the menu (after its command has run).
- While co-op starts, the join popup shows co-op steps from the game's own states: starting co-op on Battlelog,
  starting the game, looking for a co-op partner (`State_MatchmakeCoOp`/`State_Matchmaking`; the game stays hidden
  meanwhile), loading the level, in game. `ERR_MATCHMAKE_FAILED` (seen after a few minutes without a partner; the game
  then quits) shows as "No co-op match was found". Co-op can't be cancelled from the popup, only closed.
- BF3 hangs before it opens its window when `-requestStateParams` is about 512 characters or longer (514 hung, 377
  started; tested under Proton). With all six missions unlocked on every difficulty, Battlelog's `unlockedmissions`
  list pushes the co-op parameters past that, and the game quits if the list is left out. So every co-op start,
  Snow's own and the Battlelog page's, keeps only the chosen difficulty for each mission (`COOP_007:NORMAL;...`).
- A BF3 install adds Venice Unleashed when it is missing, and a BF3 repair downloads it again. A failed VU download
  only warns, since BF3 itself is fine; a running VU is left alone.

## Consequences
- Whether the length limit also exists on Windows isn't tested; the shortened list is used on both.
- Every BF3 install and repair downloads the VU client (tens of MB) into the BF3 prefix's local app data.

## Where
- `src/Snow.Core/Battlelog/JoinService.cs` (`UnlockedAt`, `ShortenCoopCommand`), `src/Snow.App/Host/BattlelogLauncher.cs`
- `src/Snow.App/Launch/BattlelogJoiner.cs` (`PlaySoloAsync`), `src/Snow.App/Host/HostCommandRunner.cs`, `src/Snow.Cli/Commands/LaunchCommands.cs`
- `src/Snow.Gui/ViewModels/CoopDialogViewModel.cs`, `src/Snow.Gui/Views/MainWindow.axaml` (`CoopPanel`), `src/Snow.Gui/ViewModels/JoinStatusViewModel.Coop.cs` (`RunCoopAsync`), `src/Snow.Core/Game/GameStatus.cs`
- `src/Snow.Gui/ViewModels/GameViewModel.cs` (`BuildPlayOptions`), `src/Snow.Gui/Services/AppHost.cs` (`PlayCampaignAsync`)
- `src/Snow.App/DownloadJobs.cs` (`WithVeniceUnleashedAsync`), `src/Snow.App/InstallService.cs` (`AddVeniceUnleashedAsync`)
