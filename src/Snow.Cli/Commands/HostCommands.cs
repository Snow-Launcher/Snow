namespace Snow.Cli;

internal sealed class HostCommands(SnowSession session, GameResolver gameResolver, SnowHostFactory hostFactory)
{
    internal async Task<int> BattlelogAsync(string[] args)
    {
        var section = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-'))?.ToLowerInvariant() ?? "bf3";
        if (!CliSupport.HasBattlelogJoin(section))
        {
            Console.Error.WriteLine("Usage: snow battlelog [bf3|bf4|bfh] [--print]");
            return 2;
        }

        var accessToken = await session.GetAccessTokenAsync();
        if (accessToken is null)
        {
            Console.Error.WriteLine("Not signed in. Run: snow login");
            return 1;
        }

        var url = await BattlelogSession.BrowserSignInUrlAsync(accessToken, section, CancellationToken.None);
        if (args.Contains("--print"))
        {
            Console.WriteLine(url);
            return 0;
        }
        var browser = BattlelogBrowser.Open(url);
        Console.WriteLine($"Opened Battlelog ({section}) signed in, in {browser}.");
        return 0;
    }

    internal async Task<int> ServeAsync(string[] args)
    {
        PresenceMode? presence = CliSupport.ValueAfter(args, "--presence") is { } p
            ? Enum.TryParse<PresenceMode>(p, ignoreCase: true, out var mode) ? mode : null
            : null;
        if (CliSupport.ValueAfter(args, "--presence") is { } given && presence is null)
        {
            Console.Error.WriteLine($"Unknown --presence '{given}'. Use: online, away, invisible or off.");
            return 2;
        }
        var hostOptions = new HostOptions(
            Battlelog: args.Contains("--no-battlelog") ? false : null,
            Presence: presence,
            StubEa: args.Contains("--stub-ea"),
            LsxAtStart: args.Contains("--lsx"),
            Verbose: args.Contains("--verbose"));

        var restart = false;
        await using (var host = hostFactory.Create(hostOptions, ConsoleReporter.Instance))
        {
            if (!await host.StartAsync()) return 1;
            if (host.BattlelogEnabled && !host.BattlelogRunning) return 1;
            host.PlayingChanged += game => Console.WriteLine(game is null ? "No game running." : $"Playing {game.DisplayName}.");

            Console.WriteLine(host.BattlelogRunning
                ? "Open battlelog.battlefield.com, pick a server and click Join/Play. Press Ctrl+C to stop."
                : "Snow is running. Press Ctrl+C to stop.");
            using var cts = new CancellationTokenSource();
            using var stopSignals = CliSupport.StopOnSignals(cts);
            var stopped = Task.Delay(Timeout.Infinite, cts.Token);
            restart = await Task.WhenAny(stopped, host.RestartRequested) == host.RestartRequested;
        }
        if (restart && File.Exists(SelfUpdate.InstalledPath))
        {
            var next = new System.Diagnostics.ProcessStartInfo(SelfUpdate.InstalledPath) { UseShellExecute = false };
            foreach (var a in args) next.ArgumentList.Add(a);
            System.Diagnostics.Process.Start(next)?.Dispose();
            Console.WriteLine($"Snow restarted with the new version.");
        }
        return 0;
    }

    internal async Task<int> WatchAsync(string[] args)
    {
        var (alias, _) = CliSupport.ParseGameAndDir(args);
        var profile = await gameResolver.ResolveAsync(alias, ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"Could not resolve '{alias}' (sign in, or confirm it's owned)."); return 1; }
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "sessions");
        Directory.CreateDirectory(dir);
        var logPath = Path.Combine(dir, $"session-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        using var log = new StreamWriter(logPath, append: true) { AutoFlush = true };

        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);

        Console.WriteLine($"Watching {profile.DisplayName}. Logging to {logPath}");
        Console.WriteLine("(waiting for the game; press Ctrl+C to stop)");

        var watcher = new Snow.Core.Game.GameWatcher(profile);
        watcher.Event += e =>
        {
            var line = $"{e.At:HH:mm:ss}  {e.Kind,-7}  {e.Detail}";
            Console.WriteLine(line);
            log.WriteLine($"{e.At:yyyy-MM-dd HH:mm:ss}\t{e.Kind}\t{e.Detail}");
        };

        var events = await watcher.RunAsync(cts.Token);

        var ending = events.LastOrDefault(e => e.Kind is "process" or "watch");
        var lastState = events.LastOrDefault(e => e.Kind == "state");
        Console.WriteLine("---");
        Console.WriteLine(cts.IsCancellationRequested
            ? $"Stopped watching (Ctrl+C){(ending is null ? "" : $"; last: {ending.Detail}")}"
            : $"Ended: {ending?.Detail ?? "the watch stopped without the game being seen."}");
        Console.WriteLine(lastState is null
            ? "No game-state events were captured (the pipe may not expose them)."
            : $"Last game state: {lastState.Detail}");
        Console.WriteLine($"Full session log: {logPath}");
        return 0;
    }

    internal static async Task<int> DownloadsCommandAsync(string[] args)
    {
        var action = args.Length > 1 ? args[1].ToLowerInvariant() : "list";
        var command = action switch
        {
            "pause" or "resume" or "cancel" when args.Length > 2 => new HostCommand("jobs-" + action, Game: string.Join(' ', args.Skip(2))),
            "list" => new HostCommand("jobs"),
            _ => null,
        };
        if (command is null) { Console.Error.WriteLine("Usage: snow downloads [pause|resume|cancel <game>]"); return 2; }
        var quiet = new QuietReporter();
        var code = await HostControl.TryRunAsync(command, quiet);
        if (code is null) { Console.WriteLine("Snow isn't running (snow serve): downloads run in the terminal that started them."); return 1; }
        return code.Value;
    }
}
