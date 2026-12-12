namespace Snow.Cli;

internal sealed class SettingsCommands(GameResolver gameResolver, CloudSaves cloudSaves, ISettingsStore settingsStore, Notifications notifications,
    LaunchProfiles launchProfiles)
{
    internal async Task<int> CloudCommandAsync(string[] args)
    {
        const string usage = "Usage: snow cloud [on|off] | snow cloud <game> [status | pull | push | on | off] [--force]";
        if (args.Length < 2 || args[1] is "on" or "off")
        {
            if (args.Length >= 2) cloudSaves.Set(null, args[1] == "on");
            var settings = settingsStore.Load();
            Console.WriteLine($"Cloud saves: {(settings.CloudSaves ? "on" : "off")}{(settings.CloudSavesOff.Count > 0 ? $" (off for: {string.Join(", ", settings.CloudSavesOff)})" : "")}");
            return 0;
        }
        var profile = await gameResolver.ResolveAsync(args[1], ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"No game '{args[1]}' (see: snow games)."); return 1; }
        var action = args.Length > 2 ? args[2].ToLowerInvariant() : "status";
        var cloud = cloudSaves;
        var force = args.Contains("--force");
        switch (action)
        {
            case "on" or "off":
                cloudSaves.Set(profile.Id, action == "on");
                Console.WriteLine($"{profile.DisplayName}: cloud saves {action}.");
                return 0;
            case "pull":
                return await cloud.PullAsync(profile, ConsoleReporter.Instance, cloudWins: force) ? 0 : 1;
            case "push":
                return await cloud.PushAsync(profile, ConsoleReporter.Instance, localWins: force) ? 0 : 1;
            case "status":
                if (await cloud.StatusAsync(profile) is not { } entries) { Console.WriteLine($"EA keeps no cloud save for {profile.DisplayName}."); return 0; }
                Console.WriteLine($"{profile.DisplayName}: cloud saves {(cloudSaves.Enabled(profile.Id) ? "on" : "off")}.");
                static string When(DateTimeOffset? t) => t is { } v ? v.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "-";
                foreach (var e in entries)
                {
                    var state = e.Winner switch
                    {
                        SaveSide.Same => "in sync",
                        SaveSide.Cloud when e.LocalSize is null => "only in the cloud: fetched at the next start",
                        SaveSide.Cloud => "the cloud's is newer: fetched at the next start" + (e.Conflict ? " (yours is backed up)" : ""),
                        SaveSide.Local when e.CloudSize is null => "only here: uploaded after you play",
                        SaveSide.Choose => "differs, never synced: you choose (pull --force / push --force)",
                        _ => "yours is newer: uploaded after you play" + (e.Conflict ? " (the cloud's is backed up)" : ""),
                    };
                    Console.WriteLine($"  {e.Path[(e.Path.LastIndexOf('/') + 1)..],-28} here {When(e.LocalTime),-16} cloud {When(e.CloudTime),-16} {state}");
                }
                return 0;
            default:
                Console.Error.WriteLine(usage);
                return 2;
        }
    }

    internal int NotificationsCommand(string[] args)
    {
        static string State(bool on) => on ? "on" : "off";
        if (args.Length >= 2 && args[1] is "on" or "off") { notifications.Set(null, args[1] == "on"); }
        else if (args.Length >= 2 && args[1] == "test")
        {
            notifications.Show(NotificationKind.Updates, "Snow", "Notifications work.");
            Console.WriteLine(notifications.Enabled(NotificationKind.Updates) ? "Sent a test notification." : "Update notifications are off; nothing sent.");
            return 0;
        }
        else if (args.Length >= 3 && Notifications.Parse(args[1]) is { } kind && args[2] is "on" or "off") notifications.Set(kind, args[2] == "on");
        else if (args.Length >= 2) { Console.Error.WriteLine("Usage: snow notifications [on|off | updates|downloads|friends|messages|kicks on|off | test]"); return 2; }
        var settings = settingsStore.Load();
        Console.WriteLine($"Notifications: {State(settings.Notifications)}");
        foreach (var k in Enum.GetValues<NotificationKind>())
            Console.WriteLine($"  {Notifications.Name(k),-10} {State(notifications.Enabled(k))}");
        return 0;
    }

    private const string ProfilesUsage = "Usage: snow profiles <game> [list | add <name> [--args \"…\"] [--env KEY=value]… | remove <name> | default <name|none>]";

    internal async Task<int> ProfileCommandAsync(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine(ProfilesUsage); return 2; }
        string gameId, gameName;
        if (args[1].Equals("vu", StringComparison.OrdinalIgnoreCase)) (gameId, gameName) = ("vu", "Venice Unleashed");
        else
        {
            var profile = await gameResolver.ResolveAsync(args[1], ConsoleReporter.Instance);
            if (profile is null) { Console.Error.WriteLine($"No game '{args[1]}' (see: snow games)."); return 1; }
            (gameId, gameName) = (profile.Id, profile.DisplayName);
        }
        var action = args.Length > 2 ? args[2].ToLowerInvariant() : "list";
        var name = args.Length > 3 && !args[3].StartsWith("--", StringComparison.Ordinal) ? args[3] : null;
        switch (action)
        {
            case "add" or "set" when name is not null:
            {
                var env = new Dictionary<string, string>();
                for (var i = 4; i < args.Length - 1; i++)
                    if (args[i] == "--env")
                    {
                        if (LaunchProfiles.ParseVariable(args[++i]) is not { } variable) { Console.Error.WriteLine($"'{args[i]}' isn't KEY=value."); return 2; }
                        env[variable.Key] = variable.Value;
                    }
                launchProfiles.Save(gameId, new LaunchProfile(name, CliSupport.ValueAfter(args, "--args") ?? "", env.Count > 0 ? env : null));
                Console.WriteLine($"{gameName}: profile '{name}' saved. Start with it: snow launch {args[1]} --profile \"{name}\"");
                return 0;
            }
            case "remove" or "delete" when name is not null:
                Console.WriteLine(launchProfiles.Remove(gameId, name) ? $"{gameName}: profile '{name}' removed." : $"{gameName} has no profile '{name}'.");
                return 0;
            case "default" when name is not null:
                if (name.Equals("none", StringComparison.OrdinalIgnoreCase)) { launchProfiles.SetDefault(gameId, null); Console.WriteLine($"{gameName}: no default profile."); return 0; }
                if (launchProfiles.For(gameId).All(p => !p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { Console.Error.WriteLine($"{gameName} has no profile '{name}'."); return 1; }
                launchProfiles.SetDefault(gameId, name);
                Console.WriteLine($"{gameName}: '{name}' is the default now.");
                return 0;
            case "list":
                var all = launchProfiles.For(gameId);
                var defaultName = launchProfiles.DefaultName(gameId);
                if (all.Count == 0) Console.WriteLine($"{gameName} has no launch profiles. Add one: snow profiles {args[1]} add \"<name>\" --args \"…\" --env KEY=value");
                foreach (var p in all)
                {
                    Console.WriteLine($"  {p.Name}{(string.Equals(p.Name, defaultName, StringComparison.OrdinalIgnoreCase) ? "  (default)" : "")}");
                    if (p.Args.Length > 0) Console.WriteLine($"      args: {p.Args}");
                    foreach (var (key, value) in p.Variables) Console.WriteLine($"      {key}={value}");
                }
                return 0;
            default:
                Console.Error.WriteLine(ProfilesUsage);
                return 2;
        }
    }

    internal int GravatarCommand(string[] args)
    {
        var action = args.Length > 1 ? args[1].ToLowerInvariant() : "status";
        switch (action)
        {
            case "system-on":
            case "system-off":
                try
                {
                    var done = action == "system-on" ? GravatarSetup.Apply() : GravatarSetup.Remove();
                    foreach (var line in done) Console.WriteLine($"  {line}");
                    return 0;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    Console.Error.WriteLine($"Needs admin rights: {ex.Message}");
                    return 1;
                }

            case "on":
            case "off":
            {
                var on = action == "on";
                if (on != GravatarSetup.Ready || (!on && GravatarSetup.HostsReady))
                {
                    Console.WriteLine(on
                        ? $"BF4's Battlelog pages load pictures from www.gravatar.com over plain HTTP, which Gravatar no longer serves.\n" +
                          $"Snow points www.gravatar.com at itself ({GravatarSetup.HostsPath}){(OperatingSystem.IsLinux() ? " and lets programs use port 80" : "")}\n" +
                          "and fetches the pictures over HTTPS. Websites using www.gravatar.com over HTTPS lose those pictures while it's on.\n" +
                          "This needs admin rights once:"
                        : "Undoing the system change (admin rights):");
                    if (CliSupport.RunElevated($"gravatar system-{action}") != 0) { Console.Error.WriteLine("Not changed."); return 1; }
                }
                settingsStore.Update(settings => settings with { Gravatar = on });
                Console.WriteLine(on ? "Gravatar relay on. Restart `snow serve` (or the app) for it to start." : "Gravatar relay off.");
                return 0;
            }

            default:
                Console.WriteLine($"Gravatar relay: {(settingsStore.Load().Gravatar ? "on" : "off")}");
                Console.WriteLine($"  hosts entry ({GravatarSetup.HostsPath}): {(GravatarSetup.HostsReady ? "yes" : "no")}");
                if (OperatingSystem.IsLinux()) Console.WriteLine($"  port 80 usable: {(GravatarSetup.PortReady ? "yes" : "no")}");
                Console.WriteLine("Change it: snow gravatar on | off");
                return 0;
        }
    }

    internal int SettingsCommand(string[] args)
    {
        var settings = settingsStore.Load();
        if (args.Length < 3)
        {
            Console.WriteLine($"battlelog     {(settings.Battlelog ? "on" : "off")}      Answer Battlelog's Play and Join buttons");
            Console.WriteLine($"presence      {settings.Presence.ToString().ToLowerInvariant(),-9}How friends see you: online, invisible or off");
            Console.WriteLine($"shareServer   {(settings.ShareServer ? "on" : "off")}      Show Snow friends which server you're on (never the password)");
            Console.WriteLine($"appearance    {settings.Appearance.ToString().ToLowerInvariant(),-9}The app's look: system, light or dark");
            Console.WriteLine($"startAtLogin  {(settings.StartAtLogin ? "on" : "off")}      Start Snow in the tray when you log in (the app)");
            Console.WriteLine($"discord       {(settings.Discord ? "on" : "off")}      Show your game on Discord (server, map, players, Join button)");
            Console.WriteLine($"downloadLimit {Snow.Content.Download.DownloadLimit.Describe(settings.DownloadLimit),-9}Download speed cap (e.g. 5M, 500K, off)");
            Console.WriteLine($"downloadLimitPlaying {Snow.Content.Download.DownloadLimit.Describe(settings.DownloadLimitPlaying)}  The cap while a game runs (off: the one above)");
            Console.WriteLine($"updateCheck   {(settings.UpdateCheck ? "on" : "off")}      Check daily for game updates while Snow runs");
            Console.WriteLine($"autoUpdate    {(settings.AutoUpdate ? "on" : "off")}     Install what the check finds (games not running)");
            Console.WriteLine($"steamLaunch   {(settings.SteamLaunch ? "on" : "off")}     Start Steam copies through Steam (per game: on the game's page)");
            Console.WriteLine($"selfUpdate    {(settings.SelfUpdate ? "on" : "off")}     Install new Snow versions by itself (snow self-update by hand)");
            Console.WriteLine($"siteOrigin    {settings.SiteOrigin ?? "default"}   The website allowed to ask Snow for server lists");
            Console.WriteLine($"gamesDir      {settings.GamesDir ?? "default"}   Where new games go (default: {(!Snow.Core.Platform.Wine.IsNeeded ? "Program Files\\EA Games" : Snow.Core.Platform.GamesLayout.Current.GamesDir ?? "Program Files\\EA Games in the Wine prefix")})");
            Console.WriteLine($"eaPlayInLibrary {(settings.EaPlayInLibrary ? "on" : "off")}    Show EA Play games you haven't added yet in the app's library");
            Console.WriteLine($"language      {settings.Language ?? "system",-9}Games' language (system: {Snow.Core.Game.GameLanguage.SystemLocale()}); per game: snow languages");
            Console.WriteLine($"Change one: snow settings <name> <value>   ({settingsStore.FilePath})");
            return 0;
        }
        static bool? OnOff(string v) => v.ToLowerInvariant() switch { "on" or "true" or "yes" => true, "off" or "false" or "no" => false, _ => null };
        var (name, value) = (args[1].ToLowerInvariant(), args[2]);
        Func<SnowSettings, SnowSettings>? change = name switch
        {
            "battlelog" when OnOff(value) is { } b => s => s with { Battlelog = b },
            "presence" when Enum.TryParse<PresenceMode>(value, ignoreCase: true, out var m) => s => s with { Presence = m },
            "startatlogin" when OnOff(value) is { } b => s => s with { StartAtLogin = b },
            "appearance" when Enum.TryParse<Appearance>(value, ignoreCase: true, out var a) => s => s with { Appearance = a },
            "shareserver" when OnOff(value) is { } b => s => s with { ShareServer = b },
            "updatecheck" when OnOff(value) is { } b => s => s with { UpdateCheck = b },
            "discord" when OnOff(value) is { } b => s => s with { Discord = b },
            "eaplayinlibrary" when OnOff(value) is { } b => s => s with { EaPlayInLibrary = b },
            "downloadlimit" when Snow.Content.Download.DownloadLimit.Parse(value) is { } limit => s => s with { DownloadLimit = limit },
            "downloadlimitplaying" when Snow.Content.Download.DownloadLimit.Parse(value) is { } limit => s => s with { DownloadLimitPlaying = limit },
            "autoupdate" when OnOff(value) is { } b => s => s with { AutoUpdate = b },
            "steamlaunch" when OnOff(value) is { } b => s => s with { SteamLaunch = b },
            "selfupdate" when OnOff(value) is { } b => s => s with { SelfUpdate = b },
            "siteorigin" when value.ToLowerInvariant() is "default" or "none" => s => s with { SiteOrigin = null },
            "siteorigin" when Uri.TryCreate(value, UriKind.Absolute, out var site) && site.Scheme == Uri.UriSchemeHttps => s => s with { SiteOrigin = site.GetLeftPart(UriPartial.Authority) },
            "gamesdir" when value.ToLowerInvariant() is "default" or "none" => s => s with { GamesDir = null },
            "gamesdir" => s => s with { GamesDir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(value.StartsWith("~/", StringComparison.Ordinal)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), value[2..]) : value)) },
            "language" when value.ToLowerInvariant() is "system" or "default" => s => s with { Language = null },
            "language" when Snow.Core.Game.GameLanguage.Normalize(value) is { } locale => s => s with { Language = locale },
            _ => null,
        };
        if (change is null) { Console.Error.WriteLine($"Can't set {args[1]} to '{value}'. See: snow settings"); return 2; }
        settingsStore.Update(change);
        _ = HostControl.TryRunAsync(new HostCommand("settings-changed"), new QuietReporter()).GetAwaiter().GetResult();
        Console.WriteLine($"{args[1]} = {value}");
        return 0;
    }
}
