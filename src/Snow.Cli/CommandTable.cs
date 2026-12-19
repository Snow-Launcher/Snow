namespace Snow.Cli;

internal sealed record CliMatch(CliCommand Command, int Words)
{
    public string[] ArgsFor(string[] args) => args[(Words - 1)..];

    public bool AsksForHelp(string[] args)
    {
        var at = Array.FindIndex(args, HelpText.IsHelpFlag);
        return at > 0 && (!Command.PassThrough || at <= Words);
    }
}

internal static class CommandTable
{
    public static readonly IReadOnlyList<string> Sections = ["Account", "Friends", "Games", "Play", "Servers", "Linux", "Snow", "Advanced", "Debug"];

    public static readonly IReadOnlyList<CliCommand> All =
    [
        new("login", c => c.Get<AccountCommands>().LoginActiveAsync())
        {
            Section = "Account",
            Usage = [new("login", "Sign in to your EA account (opens your browser)")],
        },
        new("logout", c => Sync(c.Get<AccountCommands>().Logout()))
        {
            Section = "Account",
            Usage = [new("logout", "Sign out and forget the active account")],
        },
        new("status", c => c.Get<AccountCommands>().StatusAsync())
        {
            Section = "Account",
            Usage = [new("status", "The active account and whether its sign-in is still valid")],
        },
        new("whoami", c => c.Get<AccountCommands>().WhoAmIAsync())
        {
            Section = "Account",
            Usage = [new("whoami", "Your Battlefield soldier (signs in to Battlelog)")],
        },
        new("accounts", c => c.Get<AccountCommands>().AccountCommandAsync(c.Args))
        {
            Aliases = ["account"],
            Section = "Account",
            Usage =
            [
                new("accounts [list]", "Your accounts; * marks the active one"),
                new("accounts use <id>", "Make another account the active one"),
                new("accounts add [id]", "Sign in to one more account"),
                new("accounts remove <id>", "Forget an account"),
            ],
        },

        new("friends", c => c.Get<FriendsCommands>().FriendsCommandAsync(c.Args))
        {
            Aliases = ["friend"],
            Section = "Friends",
            Usage =
            [
                new("friends [list] [--json]", "Your friends, and requests waiting either way"),
                new("friends online [--wait s] [--json]", "Who's online or in a game right now, and where"),
                new("friends watch", "Follow your friends' status live (Ctrl+C stops)"),
                new("friends join <name> [--password p]", "Join a friend's server and squad (BF3, BF4, Hardline, VU)"),
                new("friends search <name>", "Find EA players"),
                new("friends add <name|id>", "Send a friend request"),
                new("friends accept|decline <name|id>", "Answer a request someone sent you"),
                new("friends cancel <name|id>", "Withdraw a request you sent"),
                new("friends block|unblock <name|id>", "Block a player, or unblock one you blocked"),
            ],
            Options =
            [
                new("--json", "list, online: print JSON"),
                new("--wait <seconds>", "online: how long to wait for friends' status (default 5)"),
                new("--include-me", "online, watch: list yourself too"),
                new("--playing <text>", "online, watch: show yourself with this status meanwhile"),
                new("--password <p>", "join: the server's password (also --pw)"),
                new("--server-only", "join: the server, not their squad"),
                new("--spectate", "join: as a spectator"),
            ],
        },
        new("profile", c => c.Get<SettingsCommands>().ProfileCommandAsync(c.Args))
        {
            AliasOf = "profiles",
            When = LooksLikeLaunchProfiles,
        },
        new("player", c => c.Get<FriendsCommands>().PlayerAsync(c.Args))
        {
            Aliases = ["profile"],
            Section = "Friends",
            Usage = [new("player <name> [--json]", "Another EA player's friends and games, as far as they share them")],
        },
        new("reports", c => c.Get<ReportCommands>().ReportsAsync(c.Args))
        {
            Aliases = ["report"],
            Section = "Friends",
            Usage = [new("reports [bf3|bf4] [--stats]", "Your battle reports from every signed-in account")],
            Options = [new("--stats", "Kills, deaths, accuracy and headshots for the newest 10, with averages")],
        },

        new("games", c => c.Get<LibraryCommands>().ListGamesAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("games [--dlc]", "Your owned games (--dlc: your DLCs)")],
        },
        new("dlc", c => c.Get<GameFileCommands>().DlcListAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("dlc [game]", "A game's owned DLCs and which are installed")],
        },
        new("eaplay", c => c.Get<EaPlayCommands>().EaPlayCommandAsync(c.Args))
        {
            Section = "Games",
            Aliases = ["ea-play"],
            Usage =
            [
                new("eaplay [--missing] [--pro]", "EA Play games, and which are in your library"),
                new("eaplay add <game|offerId>", "Add an EA Play game to your library"),
            ],
            Options =
            [
                new("--missing", "Only games not in your library yet"),
                new("--pro | --standard", "The EA Play Pro or EA Play catalog (default: your membership's)"),
                new("--json", "Machine-readable output"),
            ],
        },
        new("art", c => c.Get<LibraryCommands>().ArtAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("art [game] [--out dir]", "Save cover, key art and logo (all games if none named)")],
            Options =
            [
                new("--out <dir>", "Where the pictures go"),
                new("--slug <slug>", "A store slug instead of an owned game"),
                new("--json", "Print the store's artwork data instead of saving"),
            ],
        },
        new("download", c => c.Get<GameFileCommands>().DownloadAsync(c.Args))
        {
            Section = "Games",
            Usage =
            [
                new("download [game] [folder]", "Download, then set up automatically; files already\nin the folder are used"),
                new("download <game> --with-dlc", "The game and then every DLC you own for it"),
                new("download <game> --dlc [name]", "The game's owned DLCs (or one of them)"),
                new("download <game> --build [version]", "An older build, which updates then leave alone;\nwithout a version: the list. Newest again: live"),
            ],
            Options =
            [
                new("--out <dir>", "Where it goes (the same as naming the folder)"),
                new("--language <l,...>", "Only these languages (default: yours; also --languages)"),
                new("--all-languages", "Every language"),
                new("--verify", "Check every file afterwards"),
                new("--jobs <n>", "Files fetched at once (default 16)"),
                new("--no-resume", "Start over instead of going on with a stopped download"),
                new("--max <n> | --only <path>", "Only some files (for testing; not set up)"),
            ],
        },
        new("download vu", async c => await c.Get<LaunchCommands>().InstallVuAsync().ConfigureAwait(false) ? 0 : 1)
        {
            Section = "Games",
            Usage = [new("download vu", "Install Venice Unleashed (BF3 mod)")],
        },
        new("update", c => c.Get<GameFileCommands>().UpdateCommandAsync(c.Args))
        {
            Aliases = ["updates"],
            Section = "Games",
            Usage = [new("update [game] [--check]", "Update installed games (only changed files)")],
            Options =
            [
                new("--check", "Only look for updates"),
                new("--verbose", "With --check: list the files that differ"),
                new("--verify", "Check every file afterwards"),
            ],
        },
        new("repair", c => c.Get<GameFileCommands>().RepairAsync(c.Args))
        {
            Aliases = ["verify"],
            Section = "Games",
            Usage = [new("repair <game>", "Check every file, fix broken ones, set it up again")],
        },
        new("move", c => c.Get<GameFileCommands>().MoveAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("move <game> <folder>", "Move a game (another drive too), registry included")],
        },
        new("uninstall", c => c.Get<GameFileCommands>().RemoveGameAsync(c.Args))
        {
            AliasOf = "remove",
            When = args => args.Skip(1).Any(a => !a.StartsWith('-')),
        },
        new("remove", c => c.Get<GameFileCommands>().RemoveGameAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("remove <game> [--yes]", "Remove a game (shown first; --yes removes it)")],
        },
        new("languages", c => c.Get<GameFileCommands>().LanguageCommandAsync(c.Args))
        {
            Aliases = ["language"],
            Section = "Games",
            Usage =
            [
                new("languages", "Each installed game's language (default: settings language)"),
                new("languages <game> <locale|default>", "Pick a game's language (missing ones are downloaded)"),
                new("languages <game> prune [--yes]", "Delete its other languages' files (--list: show them)"),
            ],
        },
        new("locate", c => c.Get<LibraryCommands>().LocateAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("locate [game] [dir]", "Where a game is installed")],
        },
        new("setup", c => c.Get<WineCommands>().SetupCommandAsync(c.Args))
        {
            Section = "Games",
            Usage = [new("setup [game] [dir]", OperatingSystem.IsWindows() ? "Installer step, license and PunkBuster" : "Wine prefix, installer step, license and PunkBuster")],
        },
        new("activate", c => c.Get<ActivationCommands>().ActivateAsync(c.Args))
        {
            Section = "Games",
            Usage =
            [
                new("activate [game] [dir] [--force]", "Write the license (keeps a valid one)"),
                new("activate [game] --verify | --inspect", "Check the license against this machine"),
                new("activate [game] --restore", "Put back the license Snow replaced"),
            ],
            Options =
            [
                new("--force", "Write a new license even if the one there is valid"),
                new("--content <id>", "The content id, when Snow can't look it up"),
                new("--version <n>", "--verify: the OOA version to hash with"),
                new("--dump", "--verify: print what goes into the hash"),
            ],
        },
        new("punkbuster", c => c.Get<WineCommands>().PunkBusterCommandAsync(c.Args))
        {
            Aliases = ["pb"],
            Section = "Games",
            Usage = [new("punkbuster [game] [dir]", "Install or update PunkBuster (BF3, BF4, Hardline;\nall installed ones if no game is named)")],
        },
        new("cloud", c => c.Get<SettingsCommands>().CloudCommandAsync(c.Args))
        {
            Section = "Games",
            Usage =
            [
                new("cloud [on|off]", "Cloud saves (synced around every start)"),
                new("cloud <game> [status|pull|push|on|off]", "One game's cloud saves"),
            ],
            Options = [new("--force", "pull, push: overwrite the other side even if it's newer")],
        },
        new("profiles", c => c.Get<SettingsCommands>().ProfileCommandAsync(c.Args))
        {
            Section = "Games",
            Usage =
            [
                new("profiles <game> [list]", "Named launch options (snow launch <game> --profile <name>)"),
                new("profiles <game> add <name> [options]", "Add or change one: --args \"...\" --env KEY=value"),
                new("profiles <game> remove <name>", "Remove one"),
                new("profiles <game> default <name|none>", "The one used when no --profile is given"),
            ],
        },

        new("serve", c => c.Get<HostCommands>().ServeAsync(c.Args))
        {
            Section = "Play",
            Usage = [new("serve [--presence p]", "Keep Snow running: Battlelog launcher, LSX, your status")],
            Options =
            [
                new("--presence <p>", "How friends see you: online, away, invisible or off"),
                new("--no-battlelog", "Don't answer Battlelog's Play and Join buttons"),
                new("--lsx", "Serve LSX from the start"),
                new("--stub-ea", "Point the EA client path at Snow while it runs"),
                new("--verbose", "Show more of what happens"),
            ],
        },
        new("battlelog", c => c.Get<HostCommands>().BattlelogAsync(c.Args))
        {
            Section = "Play",
            Usage = [new("battlelog [bf3|bf4|bfh] [--print]", "Open Battlelog, signed in (--print: only show the address)")],
        },
        new("launch", c => c.Get<LaunchCommands>().LaunchGameAsync(c.Args))
        {
            Section = "Play",
            Usage =
            [
                new("launch [game] [dir] [--profile name]", "Start a game (BF3 and Hardline open Battlelog, signed in)"),
                new("launch <game> --campaign", "Start the campaign through Battlelog (BF3, BF4, Hardline)"),
                new("launch <game> --raw", "Start the game's exe directly, without Battlelog"),
                new("launch <game> --follow", "Start it through Snow's app and wait until the game ends\n(for Steam shortcuts)"),
                new("launch bf3 --coop [mission] [--difficulty d]", "BF3 co-op: a public match (mission number or name)"),
            ],
            Options =
            [
                new("--profile <name>", "A launch profile (also -p; see snow profiles)"),
                new("--coop [mission]", "BF3: a co-op match; any mission if none named"),
                new("--difficulty <d>", "--coop: easy, normal or hard"),
                new("--raw", "BF3: start the game itself, not through Battlelog"),
                new("--stub-ea", "Point the EA client path at Snow (Windows: needs admin)"),
                new("--steam-appid <id>", "Start it as this Steam app"),
                new("--suspended", "Windows: start it paused, to attach tools"),
                new("--verbose", "Show more of what happens"),
            ],
        },
        new("launch vu", c => c.Get<LaunchCommands>().LaunchVuAsync(c.Args))
        {
            Section = "Play",
            PassThrough = true,
            Usage = [new("launch vu [--bf3 dir] [vu://join/<id>]", "Start Venice Unleashed (installs it if needed)")],
            Options =
            [
                new("--bf3 <dir>", "vu: where BF3 is, if Snow can't find it"),
                new("--lsx", "vu: when VU asks to link your EA account"),
                new("other arguments", "vu: go to VU as they are"),
            ],
        },
        new("join", c => c.Get<LaunchCommands>().JoinCommandAsync(c.Args))
        {
            Section = "Play",
            Usage = [new("join <bf3|bf4|bfh> <serverGuid>", "Join a server directly")],
            Options =
            [
                new("--password <p>", "The server's password (also --pw)"),
                new("--role <r>", "soldier, commander or spectator"),
                new("--spectate", "The same as --role spectator"),
                new("--via-ea-app", "Join through the EA app instead of Snow"),
                new("--verbose", "Show more of what happens"),
            ],
        },
        new("watch", c => c.Get<HostCommands>().WatchAsync(c.Args))
        {
            Section = "Play",
            Usage = [new("watch [game]", "Follow a running game's state (logged to a file)")],
        },

        new("servers", c => c.Get<ServerCommands>().ServersCommandAsync(c.Args))
        {
            Section = "Servers",
            Usage =
            [
                new("servers <bf3|bf4|bfh|bf1|bfv|vu> [text] [filters]", "Server browser (bflist.io, plus EA's game server for BF3 and Battlelog for BF4 and Hardline; BF1 and BFV from EA), numbered"),
                new("servers show <number>", "A server's details, players and map rotation"),
                new("servers join <number> [--password p]", "Join one from the last list (--spectate: as spectator)"),
                new("servers fav [add|remove <number>]", "Your favourite servers"),
                new("servers recent", "Servers you played on through Snow"),
                new("servers <game> --player <name>", "Which server a player is on"),
            ],
            Options =
            [
                new("--mode <m> | --map <m>", "Only this mode or map"),
                new("--region <r>", "eu, nam, ..."),
                new("--free <n>", "At least n free slots"),
                new("--empty", "Show empty servers too"),
                new("--no-password | --ranked | --pb", "Only open, ranked or PunkBuster servers"),
                new("--friends", "Mark servers your friends play on"),
                new("--friends-only", "Only servers your friends play on"),
                new("--sort <s>", "players (default), name, map or ping"),
                new("--all", "Every match, not just 40"),
            ],
        },
        new("downloads", c => HostCommands.DownloadsCommandAsync(c.Args))
        {
            Aliases = ["queue"],
            Section = "Games",
            Usage =
            [
                new("downloads [list]", "Snow's download queue (while Snow runs)"),
                new("downloads pause|resume|cancel <game>", "Control one download"),
            ],
        },

        new("wine", c => c.Get<WineCommands>().WineCommandAsync(c.Args))
        {
            Section = "Linux",
            PassThrough = true,
            Usage =
            [
                new("wine [show]", "Show the runner and prefix"),
                new("wine set <runner|prefix|proton|wine> <v>", "Change them; runner: wine, proton or umu"),
                new("wine <game> show|reset", "One game's own runner and prefix, or drop them"),
                new("wine <game> set <runner|prefix|proton|wine> <v>", "Give one game its own"),
                new("wine run <exe> [args]", "Run a Windows program in the prefix"),
            ],
        },

        new("doctor", c => c.Get<WineCommands>().DoctorAsync())
        {
            Section = "Snow",
            Usage = [new("doctor", "Check the setup")],
        },
        new("settings", c => Sync(c.Get<SettingsCommands>().SettingsCommand(c.Args)))
        {
            Section = "Snow",
            Usage =
            [
                new("settings", "Show every setting"),
                new("settings <name> <value>", "Change one (presence, shareServer, downloadLimit, ...)"),
            ],
        },
        new("notifications", c => Sync(c.Get<SettingsCommands>().NotificationsCommand(c.Args)))
        {
            Aliases = ["notify"],
            Section = "Snow",
            Usage =
            [
                new("notifications [on|off]", "Desktop notifications"),
                new("notifications <kind> on|off", "One kind: updates, downloads, friends, messages or kicks"),
                new("notifications test", "Show a test notification"),
            ],
        },
        new("gravatar", c => Sync(c.Get<SettingsCommands>().GravatarCommand(c.Args)))
        {
            Section = "Snow",
            Usage = [new("gravatar [on|off]", "Pictures for BF4's Battlelog pages (one-time admin step)")],
        },
        new("cache", c => Sync(SnowSetupCommands.Cache(c.Args)))
        {
            Section = "Snow",
            Usage = [new("cache [clear]", "Show or clear cached game details, covers and avatars")],
        },
        new("self-update", c => SnowSetupCommands.SelfUpdateAsync(c.Args))
        {
            Section = "Snow",
            Usage = [new("self-update [--check]", "Install the newest Snow (--check: only look)")],
        },
        new("version", _ => Sync(SnowSetupCommands.Version()))
        {
            Aliases = ["--version", "-v"],
            Section = "Snow",
            Usage = [new("version", "Snow's version (also --version)")],
        },
        new("install", _ => SnowSetupCommands.InstallAsync())
        {
            Section = "Snow",
            Usage = [new("install", "Put snow on your PATH and in the app menu (Windows: disables\nthe EA app so games launch through Snow)")],
        },
        new("uninstall", c => Sync(SnowSetupCommands.Uninstall(c.Args)))
        {
            Section = "Snow",
            Usage = [new("uninstall [--purge]", "Remove Snow (--purge: also accounts and settings)")],
        },
        new("stub-ea", c => Sync(SnowSetupCommands.StubEa(c.Args)))
        {
            Section = "Snow",
            Usage = [new("stub-ea [on|off]", "Disable the EA app for game launches, or restore it (needs admin)")],
        },
        new("help", c => Sync(HelpText.Print(c.Args.Skip(1).ToArray())))
        {
            Section = "Snow",
            Usage = [new("help [command]", "This overview, or one command's help (also: snow <command> --help)")],
        },

        new("touchup", c => c.Get<GameFileCommands>().TouchupAsync(c.Args))
        {
            Section = "Advanced",
            Usage = [new("touchup <game|dir> [--language l] [--dry-run]", "Run a game's installer step again")],
        },
        new("links register", _ => Sync(LaunchCommands.RegisterLinks()))
        {
            Aliases = ["join-register"],
            Section = "Advanced",
            Usage = [new("links register", "Point snow:// links at this Snow")],
        },

        new("debug personas", c => c.Get<AccountCommands>().DebugPersonasAsync())
        {
            Aliases = ["debug-personas"],
            Section = "Debug",
            Usage = [new("debug personas", "Your Battlelog personas, as Battlelog sends them")],
        },
        new("debug battlelog", c => c.Get<LibraryCommands>().BattlelogGetAsync(c.Args))
        {
            Aliases = ["bl-get"],
            Section = "Debug",
            Usage = [new("debug battlelog </bf3/...> [--xhr]", "Fetch a Battlelog page, signed in")],
        },
        new("debug sal", c => c.Get<LibraryCommands>().SalCommandAsync(c.Args))
        {
            Aliases = ["sal"],
            Section = "Debug",
            Usage = [new("debug sal <query|@file.gql> [--vars json]", "Run a GraphQL query against EA (--persisted <name>)")],
        },
        new("debug entitlements", c => c.Get<LibraryCommands>().EntitlementsAsync(c.Args))
        {
            Aliases = ["entitlements"],
            Section = "Debug",
            Usage = [new("debug entitlements [group] [--names]", "Everything the account owns, raw")],
        },
        new("debug catalog", c => c.Get<LibraryCommands>().CatalogAsync(c.Args))
        {
            Aliases = ["catalog"],
            Section = "Debug",
            Usage = [new("debug catalog [offerId] [--raw]", "What EA's catalog says about an offer (--language l)")],
        },
        new("debug download-info", c => c.Get<GameFileCommands>().DownloadInfoAsync(c.Args))
        {
            Aliases = ["download-info"],
            Section = "Debug",
            Usage = [new("debug download-info [offerId] [--build v]", "An offer's builds and download address (--build: one that isn't live)")],
        },
        new("debug download-list", c => c.Get<GameFileCommands>().DownloadListAsync(c.Args))
        {
            Aliases = ["download-list"],
            Section = "Debug",
            Usage = [new("debug download-list [offerId] [--all] [--build v]", "The files in an offer's download (--build: another build)")],
        },
    ];

    public static CliMatch? Find(string[] args)
    {
        args = args.Where(a => !HelpText.IsHelpFlag(a)).ToArray();
        CliMatch? best = null;
        foreach (var command in All)
            if (command.Matches(args) is > 0 and var words && words > (best?.Words ?? 0))
                best = new CliMatch(command, words);
        return best;
    }

    public static IReadOnlyList<CliCommand> Group(string name) =>
        All.Where(c => c.Listed && string.Equals(c.Group, name, StringComparison.OrdinalIgnoreCase)).ToList();

    internal static bool LooksLikeLaunchProfiles(string[] args) =>
        args.Length > 2 ? args[2].ToLowerInvariant() is "list" or "add" or "set" or "remove" or "delete" or "default"
        : args.Length == 2 && (args[1].Equals("vu", StringComparison.OrdinalIgnoreCase) || KnownGames.ByAlias(args[1].ToLowerInvariant()) is not null);

    private static Task<int> Sync(int exitCode) => Task.FromResult(exitCode);
}
