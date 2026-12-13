namespace Snow.Cli;

internal sealed class LaunchCommands(GameResolver gameResolver, LaunchServiceFactory launchFactory, LibraryService libraryService, InstallLocator locator, SnowSession session)
{
    private static string? CoopMissionId(string pick)
    {
        var missions = Snow.Core.Battlelog.JoinService.CoopMissions;
        if (int.TryParse(pick, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= missions.Count)
            return missions[number - 1].Id;
        foreach (var (id, name) in missions)
            if (id.Equals(pick, StringComparison.OrdinalIgnoreCase) || name.Contains(pick, StringComparison.OrdinalIgnoreCase))
                return id;
        return pick.Equals("any", StringComparison.OrdinalIgnoreCase) ? "any" : null;
    }

    internal async Task<int> LaunchGameAsync(string[] args)
    {
        var (alias, dirArg) = CliSupport.ParseGameAndDir(args);
        var profile = await gameResolver.ResolveAsync(alias, ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"Could not resolve '{alias}' (sign in, or confirm it's owned)."); return 1; }
        var follow = args.Contains("--follow");
        if (follow)
        {
            ConsoleWindow.HideIfOwn();
            await EnsureAppAsync(CancellationToken.None);
        }
        async Task<int> Followed(int hosted, CancellationToken cancellationToken) =>
            follow && locator.Locate(profile, dirArg) is { } install ? await FollowAsync(hosted, install.InstallDir, null, cancellationToken) : hosted;

        var direct = args.Contains("--raw") || args.Contains("--suspended");
        var solo = args.Contains("--campaign") || args.Contains("--coop");
        if (LaunchService.StartsThroughBattlelog(profile.Id) && !solo && !direct)
        {
            if (!follow) await EnsureAppAsync(CancellationToken.None);
            return await OpenBattlelogAsync(profile.Id);
        }
        if (LaunchService.HasCampaign(profile.Id) && solo && !direct)
        {
            string? mission = null;
            if (args.Contains("--coop"))
            {
                var pick = CliSupport.ValueAfter(args, "--coop");
                mission = pick is null || pick.StartsWith('-') ? "any" : CoopMissionId(pick);
                if (mission is null)
                {
                    Console.Error.WriteLine($"No co-op mission '{pick}'. Missions:");
                    foreach (var (coop, i) in Snow.Core.Battlelog.JoinService.CoopMissions.Select((m, i) => (m, i))) Console.Error.WriteLine($"  {i + 1}  {coop.Name}   {coop.Id}");
                    return 2;
                }
            }
            var difficulty = (CliSupport.ValueAfter(args, "--difficulty") ?? "normal").ToUpperInvariant();
            if (difficulty is not ("EASY" or "NORMAL" or "HARD")) { Console.Error.WriteLine("Difficulty: easy, normal or hard."); return 2; }
            var soloProfile = CliSupport.ValueAfter(args, "--profile") ?? CliSupport.ValueAfter(args, "-p");
            using var soloCts = new CancellationTokenSource();
            using var soloSignals = CliSupport.StopOnSignals(soloCts);
            if (await HostControl.TryRunAsync(new HostCommand("solo", Game: profile.Id, CoopMission: mission, Difficulty: difficulty, Profile: soloProfile), ConsoleReporter.Instance, soloCts.Token) is { } done)
                return await Followed(done, soloCts.Token);
            return await launchFactory.Create().PlaySoloAsync(profile, mission, difficulty, soloProfile, ConsoleReporter.Instance, soloCts.Token) ? 0 : 1;
        }

        var profileName = CliSupport.ValueAfter(args, "--profile") ?? CliSupport.ValueAfter(args, "-p");
        var launchOptions = new LaunchOptions(dirArg, CliSupport.ValueAfter(args, "--steam-appid"), args.Contains("--stub-ea"), args.Contains("--verbose"), profileName);
        var launcher = launchFactory.Create();
        launcher.Cloud.Ask = SaveConflictDialog.AskHereAsync;

        if (args.Contains("--suspended"))
        {
            if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("--suspended is Windows-only."); return 1; }
            using var pausedCts = new CancellationTokenSource();
            using var pausedSignals = CliSupport.StopOnSignals(pausedCts);
            var pausedOptions = launchOptions with
            {
                Paused = pid => Task.Run(() =>
                {
                    Console.WriteLine($"Created {profile.DisplayName} SUSPENDED with EA environment. PID={pid}");
                    Console.WriteLine("Attach your instrumentation to that PID now, then press Enter to resume...");
                    Console.ReadLine();
                    Console.WriteLine("Resuming.");
                }),
            };
            try { return await launcher.LaunchAsync(profile, pausedOptions, ConsoleReporter.Instance, pausedCts.Token) ? 0 : 1; }
            catch (System.ComponentModel.Win32Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }

        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);
        if (launchOptions.SteamAppId is null && !launchOptions.StubEa &&
            await HostControl.TryRunAsync(new HostCommand("launch", Game: alias, Dir: dirArg, Profile: profileName), ConsoleReporter.Instance, cts.Token) is { } hosted)
            return await Followed(hosted, cts.Token);
        return await launcher.LaunchAsync(profile, launchOptions, ConsoleReporter.Instance, cts.Token) ? 0 : 1;
    }

    internal Task<bool> InstallVuAsync() => launchFactory.Create().InstallVuAsync(ConsoleReporter.Instance);

    internal async Task<int> LaunchVuAsync(string[] args)
    {
        var passThrough = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] is "--bf3" or "--profile" or "-p") { i++; continue; }
            if (args[i] is "--verbose" or "--stub-ea" or "--lsx" or "--no-lsx") continue;
            passThrough.Add(args[i].Contains(' ') ? $"\"{args[i]}\"" : args[i]);
        }
        var vuOptions = new VuLaunchOptions(CliSupport.ValueAfter(args, "--bf3"), string.Join(' ', passThrough),
            UseLsx: args.Contains("--lsx"), StubEa: args.Contains("--stub-ea"), Verbose: args.Contains("--verbose"),
            Profile: CliSupport.ValueAfter(args, "--profile") ?? CliSupport.ValueAfter(args, "-p"));
        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);
        if (await HostControl.TryRunAsync(new HostCommand("launch-vu", Dir: vuOptions.Bf3Dir, Args: vuOptions.ExtraArgs, UseLsx: vuOptions.UseLsx, Profile: vuOptions.Profile),
                ConsoleReporter.Instance, cts.Token) is { } hosted)
            return hosted;
        return await launchFactory.Create().LaunchVuAsync(vuOptions, ConsoleReporter.Instance, cts.Token) ? 0 : 1;
    }

    internal async Task<int> HandleLink2EaAsync(string link)
    {
        if (Link2EaScheme.SteamAppId(link) is not { } steamAppId)
        {
            Console.Error.WriteLine($"Snow can't start this Steam link: {link}");
            return 2;
        }
        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);
        await EnsureAppAsync(cts.Token);
        if (SteamCopy.KnownGame(steamAppId) is { } known && SteamCopy.AppId(known.Dir) == steamAppId)
        {
            if (LaunchService.StartsThroughBattlelog(known.Game)) return await OpenBattlelogAsync(known.Game);
            if (await HostControl.TryRunAsync(new HostCommand("launch", Game: known.Game, Dir: known.Dir, FromSteam: true),
                    ConsoleReporter.Instance, cts.Token) is { } hostedKnown)
                return await FollowAsync(hostedKnown, known.Dir, steamAppId, cts.Token);
        }
        var game = await SteamGameAsync(steamAppId);
        if (game is null)
        {
            Console.Error.WriteLine($"No installed game has Steam app {steamAppId} (steam_appid.txt).");
            return 1;
        }
        SteamCopy.Remember(steamAppId, game.Profile.Id, game.InstallDir);
        if (LaunchService.StartsThroughBattlelog(game.Profile.Id)) return await OpenBattlelogAsync(game.Profile.Id);
        if (await HostControl.TryRunAsync(new HostCommand("launch", Game: game.Profile.Id, Dir: game.InstallDir, FromSteam: true),
                ConsoleReporter.Instance, cts.Token) is { } hosted)
            return await FollowAsync(hosted, game.InstallDir, steamAppId, cts.Token);
        var options = new LaunchOptions(game.InstallDir, steamAppId, StubEa: !EaClientStubNeedsElevation, FromSteam: true);
        using var presence = ShowInSteam(steamAppId, game.InstallDir);
        return await launchFactory.Create().LaunchAsync(game.Profile, options, ConsoleReporter.Instance, cts.Token) ? 0 : 1;
    }

    private static readonly TimeSpan AppStartWait = TimeSpan.FromSeconds(30);

    private async Task<int> OpenBattlelogAsync(string section)
    {
        try
        {
            if (await session.GetAccessTokenAsync() is not { } token)
            {
                BattlelogBrowser.Open($"https://battlelog.battlefield.com/{section}/");
                Console.Error.WriteLine("Not signed in to EA, so Battlelog opened signed out. Run: snow login");
                return 0;
            }
            BattlelogBrowser.Open(await BattlelogSession.BrowserSignInUrlAsync(token, section, CancellationToken.None));
            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException
                                       or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Battlelog: {ex.Message}");
            return 1;
        }
    }

    private static async Task EnsureAppAsync(CancellationToken cancellationToken)
    {
        if (await HostControl.IsRunningAsync(cancellationToken) || AppNextToThis() is not { } app) return;
        try { Snow.Core.Platform.IndependentProcess.Start(app, "--tray"); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Console.Error.WriteLine($"Couldn't start Snow's app ({ex.Message}); starting the game from here.");
            return;
        }
        var until = DateTime.UtcNow + AppStartWait;
        while (DateTime.UtcNow < until && !await HostControl.IsRunningAsync(cancellationToken))
            await Task.Delay(500, cancellationToken);
    }

    private static async Task<int> FollowAsync(int hosted, string installDir, string? steamAppId, CancellationToken cancellationToken)
    {
        if (hosted != 0) return hosted;
        var presence = ShowInSteam(steamAppId, installDir);
        var held = HostControl.TryRunAsync(new HostCommand("follow", Dir: installDir), ConsoleReporter.Instance, cancellationToken);
        try
        {
            var antiCheat = GameLauncher.AntiCheatLauncherIn(Path.GetFullPath(installDir)) is not null;
            var sinceStart = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan? lastRunning = null;
            var launcherWasRunning = false;
            while (true)
            {
                if (GameLauncher.IsAnyRunningUnder(installDir)) lastRunning = sinceStart.Elapsed;
                else if (GameEnded(antiCheat, sinceStart.Elapsed, lastRunning)) break;
                var launcherRunning = AntiCheatLauncherRunning(installDir);
                if (launcherWasRunning && !launcherRunning)
                {
                    presence?.Dispose();
                    presence = ShowInSteam(steamAppId, installDir);
                }
                launcherWasRunning = launcherRunning;
                await Task.Delay(2000, cancellationToken);
            }
        }
        catch (OperationCanceledException) { }
        finally { presence?.Dispose(); }
        try { await held; }
        catch (OperationCanceledException) { }
        return hosted;
    }

    private static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan HandOver = TimeSpan.FromSeconds(4);

    internal static bool GameEnded(bool antiCheat, TimeSpan sinceStart, TimeSpan? lastRunning) =>
        lastRunning is { } last && !antiCheat ? sinceStart - last >= HandOver : sinceStart >= StartGrace;

    private static bool AntiCheatLauncherRunning(string installDir)
    {
        if (GameLauncher.AntiCheatLauncherIn(Path.GetFullPath(installDir)) is not { } launcher) return false;
        return Snow.Core.Platform.GameProcesses.RunningImagePaths().Any(p => string.Equals(p, launcher, StringComparison.OrdinalIgnoreCase));
    }

    private static Snow.Core.Platform.SteamPresence? ShowInSteam(string? steamAppId, string installDir)
    {
        if (!OperatingSystem.IsWindows() || steamAppId is null || GameLauncher.AntiCheatLauncherIn(installDir) is null) return null;
        var presence = Snow.Core.Platform.SteamPresence.Register(steamAppId, out var problem);
        if (problem is not null) Console.Error.WriteLine($"Steam won't show the game as running: {problem}.");
        return presence;
    }

    private async Task<GameInstall?> SteamGameAsync(string steamAppId)
    {
        try
        {
            if (SteamCopy.KnownGame(steamAppId) is { } known &&
                await gameResolver.ResolveAsync(known.Game, ConsoleReporter.Instance) is { } profile &&
                locator.Locate(profile, known.Dir) is { } install && SteamCopy.AppId(install.InstallDir) == steamAppId)
                return install;
            return (await libraryService.InstalledGamesAsync()).FirstOrDefault(g => SteamCopy.AppId(g.InstallDir) == steamAppId);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or TaskCanceledException
                                       or Snow.Content.Library.SalGraphQlException or NotSignedInException)
        {
            Console.Error.WriteLine($"Snow couldn't look through your library: {ex.Message}");
            return null;
        }
    }

    internal async Task<int> HandleSnowLinkAsync(string link)
    {
        SnowLink parsed;
        try { parsed = SnowLink.Parse(link); }
        catch (Exception ex) { Console.Error.WriteLine($"Error: {ex.Message}"); return 1; }

        if (parsed.Action == SnowAction.Join && parsed.ServerGuid is { } eaAppGuid && CliSupport.HasBattlelogJoin(parsed.GameAlias) &&
            !await HostControl.IsRunningAsync() && Snow.Core.Platform.GameProcesses.IsEaAppRunning())
        {
            Console.WriteLine("The EA app is running: joining through it.");
            return await JoinAsync(parsed.GameAlias, eaAppGuid, parsed.Password, parsed.Role, viaEaApp: true, friendPersonaId: parsed.SquadPersonaId);
        }
        if (AppNextToThis() is { } app && OpenInApp(app, link)) return 0;

        if (parsed.Action == SnowAction.Launch)
            return parsed.GameAlias == "vu"
                ? await LaunchVuAsync(["vu"])
                : await LaunchFromLinkAsync(parsed.GameAlias);

        if (parsed.ServerGuid is null) { Console.Error.WriteLine("Join link has no server GUID."); return 1; }
        if (parsed.GameAlias == "vu")
        {
            var spectate = parsed.Role.Equals("spectator", StringComparison.OrdinalIgnoreCase);
            using var cts = new CancellationTokenSource();
            using var stopSignals = CliSupport.StopOnSignals(cts);
            if (await HostControl.TryRunAsync(new HostCommand("join-vu", Server: parsed.ServerGuid, Password: parsed.Password, Spectate: spectate),
                    ConsoleReporter.Instance, cts.Token) is { } hostedVu) return hostedVu;
            return await launchFactory.Create().JoinVuAsync(parsed.ServerGuid, parsed.Password, spectate, ConsoleReporter.Instance, cts.Token) ? 0 : 1;
        }
        if (!CliSupport.HasBattlelogJoin(parsed.GameAlias))
        {
            Console.Error.WriteLine($"No Battlelog server join for '{parsed.GameAlias}'; use `snow launch {parsed.GameAlias}` instead.");
            return 2;
        }
        return await JoinAsync(parsed.GameAlias, parsed.ServerGuid, parsed.Password, parsed.Role, friendPersonaId: parsed.SquadPersonaId);
    }

    private static string? AppNextToThis()
    {
        if (Environment.ProcessPath is not { } exe) return null;
        var app = Path.Combine(Path.GetDirectoryName(exe)!, OperatingSystem.IsWindows() ? "snow-app.exe" : "snow-app");
        return File.Exists(app) ? app : null;
    }

    private static bool OpenInApp(string app, string link)
    {
        var start = new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = false };
        start.ArgumentList.Add(link);
        try
        {
            System.Diagnostics.Process.Start(start)?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Console.Error.WriteLine($"Couldn't open Snow's app ({ex.Message}); joining from here.");
            return false;
        }
    }

    private async Task<int> LaunchFromLinkAsync(string alias)
    {
        using (var cts = new CancellationTokenSource())
        using (CliSupport.StopOnSignals(cts))
        {
            if (await HostControl.TryRunAsync(new HostCommand("launch", Game: alias), ConsoleReporter.Instance, cts.Token) is { } hosted)
                return hosted;
        }
        if (EaClientStubNeedsElevation)
        {
            Console.Error.WriteLine("Launching without the EA client stub: it changes machine-wide registry values, which needs administrator rights.");
            Console.Error.WriteLine("Games that need it (Battlefield Hardline, Battlefield V) may hand off to the EA app. To stub it, run Snow as administrator: snow launch " + alias + " --stub-ea");
            return await LaunchGameAsync(new[] { "launch", alias });
        }
        return await LaunchGameAsync(new[] { "launch", alias, "--stub-ea" });
    }

    private static bool EaClientStubNeedsElevation =>
        OperatingSystem.IsWindows() && !Snow.Core.Platform.Wine.IsNeeded && !Environment.IsPrivilegedProcess;

    internal async Task<int> JoinAsync(string alias, string guid,
        string? password, string role, bool viaEaApp = false, bool verbose = false, string? friendPersonaId = null)
    {
        var profile = await gameResolver.ResolveAsync(alias, ConsoleReporter.Instance);
        if (profile is null)
        {
            Console.Error.WriteLine($"Could not resolve '{alias}' (sign in / confirm ownership, or use --via-ea-app).");
            return 1;
        }
        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);
        if (!viaEaApp && await HostControl.TryRunAsync(new HostCommand("join", Game: alias, Server: guid, Password: password, Role: role, FriendPersonaId: friendPersonaId),
                ConsoleReporter.Instance, cts.Token) is { } hosted)
            return hosted;
        return await launchFactory.Create()
            .JoinAsync(profile, guid, password, role, viaEaApp, verbose, ConsoleReporter.Instance, friendPersonaId, cts.Token) ? 0 : 1;
    }

    private static (string? pw, string role, bool viaEaApp) ParseJoinOptions(string[] args)
    {
        string? pw = null;
        var role = "soldier";
        var viaEaApp = false;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--via-ea-app") viaEaApp = true;
            else if (args[i] == "--spectate") role = "spectator";
            else if (i < args.Length - 1 && args[i] is "--pw" or "--password") pw = args[++i];
            else if (i < args.Length - 1 && args[i] == "--role") role = args[++i];
        }
        return (pw, role, viaEaApp);
    }

    internal async Task<int> JoinCommandAsync(string[] args)
    {
        const string usage = "Usage: snow join <bf3|bf4|bfh> <serverGuid> [--password <p>] [--role <soldier|commander|spectator>]";
        var positional = JoinPositionals(args);
        if (positional.Count < 2)
        {
            Console.Error.WriteLine(usage);
            return 2;
        }
        var (alias, guid) = (positional[0].ToLowerInvariant(), positional[1]);
        if (!CliSupport.HasBattlelogJoin(alias))
        {
            Console.Error.WriteLine(KnownGames.ByAlias(alias) is not null
                ? $"No Battlelog server join for '{alias}' (only bf3/bf4/bfh). Use `snow launch {alias}` instead."
                : $"'{positional[0]}' isn't bf3, bf4 or bfh. {usage}");
            return 2;
        }
        var (pw, role, viaEaApp) = ParseJoinOptions(args);
        return await JoinAsync(alias, guid, pw, role, viaEaApp, args.Contains("--verbose"));
    }

    internal static List<string> JoinPositionals(string[] args)
    {
        var words = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] is "--pw" or "--password" or "--role") i++;
            else if (!args[i].StartsWith('-')) words.Add(args[i]);
        }
        return words;
    }

    internal static int RegisterLinks()
    {
        if (SnowScheme.Register(Environment.ProcessPath!).Problem is { } problem)
        {
            Console.Error.WriteLine(problem);
            return 1;
        }
        Console.WriteLine($"Registered the {SnowScheme.Scheme}:// protocol. Links like " +
                          $"{SnowScheme.Scheme}://bf4/join/<serverGuid>?pw=<password> or {SnowScheme.Scheme}://bfh/launch will now work.");
        return 0;
    }
}
