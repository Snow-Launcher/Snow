using Snow.Core.Platform;

namespace Snow.Cli;

internal sealed class WineCommands(AccountStore store, GameResolver gameResolver, GameSetup gameSetup,
    IWineEnvironment wine, InstallLocator locator, PrefixSetup prefix, Dxvk dxvk, PunkBusterSetup punkBuster, LibraryService library, GameArgument gameArgument)
{
    internal async Task<int> WineCommandAsync(string[] args)
    {
        if (OperatingSystem.IsWindows())
        {
            Console.WriteLine("Windows runs games directly; the wine commands are for Linux and macOS.");
            return 0;
        }
        if (args.Length >= 3 && args[1] is not ("set" or "run" or "show") && args[2] is "set" or "reset" or "show")
        {
            var game = await gameResolver.ResolveAsync(args[1], ConsoleReporter.Instance);
            var id = game?.Id ?? args[1].ToLowerInvariant();
            var name = game?.DisplayName ?? args[1];
            var saved = Snow.Core.Platform.WineConfig.LoadSaved() ?? new Snow.Core.Platform.WineConfig();
            var games = new Dictionary<string, Snow.Core.Platform.WineGameOverride>(saved.Games ?? new(), StringComparer.OrdinalIgnoreCase);
            id = Snow.Core.Platform.WineConfig.GameKey(games.Keys, id) ?? id;
            var current = games.GetValueOrDefault(id) ?? new Snow.Core.Platform.WineGameOverride();
            if (args[2] == "reset")
            {
                games.Remove(id);
                (saved with { Games = games.Count > 0 ? games : null }).Save();
                Console.WriteLine($"{name} uses the general Wine setup again.");
                return 0;
            }
            if (args[2] == "set")
            {
                if (args.Length < 5) { Console.Error.WriteLine("Usage: snow wine <game> set <runner|prefix|proton|wine> <value>"); return 2; }
                var value = args[4];
                switch (args[3])
                {
                    case "runner":
                        if (!Snow.Core.Platform.WineConfig.TryParseRunner(value, out var r)) { Console.Error.WriteLine("Runner must be wine, proton or umu."); return 2; }
                        current = current with { Runner = r };
                        break;
                    case "prefix": current = current with { Prefix = value }; break;
                    case "proton": current = current with { Proton = value }; break;
                    case "wine": current = current with { Wine = value }; break;
                    default: Console.Error.WriteLine("Usage: snow wine <game> set <runner|prefix|proton|wine> <value>"); return 2;
                }
                games[id] = current;
                (saved with { Games = games }).Save();
            }
            var effective = Snow.Core.Platform.WineConfig.Load().ForGame(id);
            Console.WriteLine($"{name}{(games.ContainsKey(id) ? " (its own setup)" : " (the general setup)")}:");
            Console.WriteLine($"  runner  = {effective.Runner.ToString().ToLowerInvariant()}");
            Console.WriteLine($"  prefix  = {effective.Prefix}{(File.Exists(Path.Combine(effective.Prefix, "system.reg")) ? "" : "  (doesn't exist yet: created on first download/launch)")}");
            foreach (var line in RunnerLines(effective.Runner, effective.Proton, effective.Wine)) Console.WriteLine("  " + line);
            return 0;
        }

        if (args.Length >= 4 && args[1] == "set")
        {
            var saved = Snow.Core.Platform.WineConfig.LoadSaved() ?? new Snow.Core.Platform.WineConfig();
            var value = args[3];
            switch (args[2])
            {
                case "runner":
                    if (!Snow.Core.Platform.WineConfig.TryParseRunner(value, out var runner))
                    { Console.Error.WriteLine("Runner must be wine, proton or umu."); return 2; }
                    saved = saved with { Runner = runner };
                    break;
                case "prefix": saved = saved with { Prefix = value }; break;
                case "proton": saved = saved with { Proton = value }; break;
                case "wine": saved = saved with { Wine = value }; break;
                default: Console.Error.WriteLine("Usage: snow wine set <runner|prefix|proton|wine> <value>"); return 2;
            }
            saved.Save();
            Console.WriteLine($"Saved to {Snow.Core.Platform.WineConfig.FilePath}.");
        }
        else if (args.Length >= 3 && args[1] == "run")
        {
            var exe = Path.GetFullPath(args[2]);
            var commandLine = string.Join(' ', args.Skip(3).Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            var start = wine.StartInfo(exe, commandLine, Path.GetDirectoryName(exe)!);
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null) { Console.Error.WriteLine("Couldn't start it."); return 1; }
            process.WaitForExit();
            Console.WriteLine($"Exit code {process.ExitCode}.");
            return process.ExitCode == 0 ? 0 : 1;
        }
        else if (args.Length > 1 && args[1] != "show")
        {
            Console.Error.WriteLine("Usage: snow wine [show] | snow wine set <runner|prefix|proton|wine> <value> | snow wine run <exe> [args] | snow wine <game> set|reset|show");
            return 2;
        }

        var config = Snow.Core.Platform.WineConfig.Load();
        var prefixOk = File.Exists(Path.Combine(config.Prefix, "system.reg"));
        Console.WriteLine($"runner  = {config.Runner.ToString().ToLowerInvariant()}");
        Console.WriteLine($"prefix  = {config.Prefix}{(prefixOk ? "" : "  (created automatically on first download/launch)")}");
        foreach (var line in RunnerLines(config.Runner, config.Proton, config.Wine)) Console.WriteLine(line);
        foreach (var (gameId, o) in config.Games ?? new())
            Console.WriteLine($"{gameId}: its own setup ({string.Join(", ", new[] { o.Runner is { } r ? $"runner {r.ToString().ToLowerInvariant()}" : null, o.Prefix is { } pf ? $"prefix {pf}" : null, o.Proton is { } pr ? $"proton {pr}" : null, o.Wine is { } w ? $"wine {w}" : null }.Where(x => x is not null))}). See: snow wine {gameId} show");
        if (OperatingSystem.IsWindows()) Console.WriteLine("(Windows: games run directly; this only applies on Linux.)");
        return 0;
    }

    internal async Task<int> SetupCommandAsync(string[] args)
    {
        var (profile, _, dirArg) = await gameArgument.ResolveAsync(args);
        if (profile is null) return 1;
        var dir = dirArg ?? locator.Locate(profile, null)?.InstallDir;
        if (dir is null)
        {
            Console.Error.WriteLine($"{profile.DisplayName} isn't installed. Run: snow download {profile.Id}");
            return 1;
        }
        return await SetupGameAsync(profile, Path.GetFullPath(dir));
    }

    private async Task<int> SetupGameAsync(GameProfile profile, string dir) =>
        await gameSetup.SetupAsync(profile, dir, ConsoleReporter.Instance) ? 0 : 1;

    internal async Task<int> DoctorAsync()
    {
        var problems = 0;
        void Report(bool ok, string what, string? fix = null)
        {
            Console.WriteLine($"  [{(ok ? " ok " : "FAIL")}] {what}");
            if (!ok) { problems++; if (fix is not null) Console.WriteLine($"         fix: {fix}"); }
        }

        var account = await store.GetActiveAsync(CancellationToken.None);
        Report(account is not null, account is null ? "not signed in" : $"signed in ({account.DisplayName ?? account.Id})", "snow login");
        if (OperatingSystem.IsWindows() && !wine.IsNeeded)
        {
            Report(Snow.LocalServer.EaClientRedirect.IsApplied, Snow.LocalServer.EaClientRedirect.IsApplied
                    ? "games talk to Snow, not the EA app" : "games would open the EA app (it undoes Snow's redirect whenever it runs)",
                "snow stub-ea on   (asks for admin rights once)");
            Report(Snow.Core.Battlelog.Link2EaScheme.IsTaken, Snow.Core.Battlelog.Link2EaScheme.IsTaken
                    ? "Steam's Play and EA links (steam2ea://, link2ea://) open Snow" : "Steam's Play and EA links open the EA app",
                "snow stub-ea on");
            var port = Snow.LocalServer.Lsx.LsxServer.DefaultPort;
            var portHeld = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);
            var eaApp = GameProcesses.IsEaAppRunning();
            Report(!(portHeld && eaApp), (portHeld, eaApp) switch
                {
                    (true, true) => $"the EA app holds port {port}, so games can't reach Snow",
                    (true, false) => $"port {port} is Snow's",
                    _ => $"port {port} is free for Snow",
                },
                "close the EA app (tray icon -> Exit), then start Snow");
            var blockedUntil = Snow.Content.Library.EaBlock.Until;
            Report(blockedUntil is null, blockedUntil is { } until
                    ? $"EA's network is blocking Snow until {until.ToLocalTime():HH:mm} (too many requests); games still start from saved data"
                    : "EA's network isn't blocking Snow",
                "wait until then; Snow asks again by itself");
        }
        if (account is not null)
        {
            try
            {
                var installed = await library.InstalledGamesAsync();
                Report(true, installed.Count == 0 ? "no installed games found"
                    : $"{installed.Count} installed game(s): {string.Join(", ", installed.Select(g => g.Profile.DisplayName.Replace("™", "", StringComparison.Ordinal).Replace("®", "", StringComparison.Ordinal)).Order(StringComparer.CurrentCulture))}");
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or Snow.Content.Library.SalGraphQlException or TaskCanceledException)
            {
                Report(false, $"couldn't list your installed games: {ex.Message}");
            }
        }

        if (wine.IsNeeded)
        {
            CheckWine(null);
            Report(HasLib(false, "libvulkan_*.so"), "64-bit Vulkan driver", "sudo apt install mesa-vulkan-drivers");
            Report(HasLib(true, "libvulkan_*.so"), "32-bit Vulkan driver (for 32-bit games like BF3)", "sudo apt install mesa-vulkan-drivers:i386");
            var general = Snow.Core.Platform.Wine.Config;
            foreach (var gameId in (general.Games ?? new()).Keys.Order(StringComparer.Ordinal))
            {
                var own = general.ForGame(gameId);
                if (own.Runner == general.Runner && own.Prefix == general.Prefix) continue;
                using (Snow.Core.Platform.Wine.ForGame(gameId)) CheckWine(gameId);
            }
        }

        Console.WriteLine(problems == 0 ? "All good." : $"{problems} problem(s) found.");
        return problems == 0 ? 0 : 1;

        void CheckWine(string? gameId)
        {
            var config = Snow.Core.Platform.Wine.Config;
            var runnerName = config.Runner.ToString().ToLowerInvariant();
            Console.WriteLine(gameId is null ? $"Wine ({runnerName}, prefix {config.Prefix}):" : $"Wine for {gameId} ({runnerName}, prefix {config.Prefix}):");
            var version = RunQuiet(config.Runner switch
            {
                Snow.Core.Platform.WineRunner.Proton => Path.Combine(config.Proton ?? "", "files", "bin", "wine"),
                Snow.Core.Platform.WineRunner.Umu => Snow.Core.Platform.Umu.Executable ?? "umu-run",
                _ => string.IsNullOrWhiteSpace(config.Wine) ? "wine" : config.Wine,
            }, "--version");
            Report(version is not null, version is null ? $"{runnerName} not found" : $"runner: {version}",
                config.Runner switch
                {
                    Snow.Core.Platform.WineRunner.Proton => "snow wine set proton <Proton folder>",
                    Snow.Core.Platform.WineRunner.Umu => "snow setup <game>   (installs umu-launcher)",
                    _ => "snow wine set runner umu   (brings its own Proton), or install Wine from https://www.winehq.org/download",
                });
            if (config.Runner == Snow.Core.Platform.WineRunner.Wine && Snow.Core.Platform.WineVersion.OlderNote(Snow.Core.Platform.WineVersion.Parse(version)) is { } older)
            {
                Console.WriteLine($"  [warn] {older}");
                Console.WriteLine("         fix: snow wine set runner umu, or a newer Wine from https://www.winehq.org/download");
            }
            if (!wine.PrefixExists)
            {
                Console.WriteLine($"  [ -- ] prefix not created yet (snow creates it on first download/launch)");
                return;
            }
            Report(true, "prefix created");
            if (config.Runner == Snow.Core.Platform.WineRunner.Umu && Snow.Core.Platform.PrefixProcesses.Inspect(config.Prefix, null) is { Leftovers.Count: > 0 } use)
                Report(false, $"{use.Leftovers.Count} Wine process(es) left over from an earlier run (process {string.Join(", ", use.Leftovers.Take(5))}); a game started now waits for them",
                    "start the game from Snow's app and choose \"Stop them and start\"");
            if (wine.Is64BitPrefix)
            {
                var echo = Snow.Core.Platform.Wine.RunTool(@"C:\windows\syswow64\cmd.exe", CliArrays.Echo32BitCheck);
                Report(echo.Output.Contains("snow-32bit-ok", StringComparison.Ordinal), "runs 32-bit programs",
                    "sudo apt install wine32:i386   (or your distro's 32-bit Wine package)");
            }
            if (config.Runner == Snow.Core.Platform.WineRunner.Wine)
            {
                var dxvkVersion = dxvk.InstalledVersion();
                var dxvkOk = !dxvk.IsNeeded;
                Report(dxvkOk, dxvkOk ? $"DXVK {dxvkVersion}" : dxvkVersion is null ? "DXVK not installed" : "DXVK replaced (Wine updated the prefix)",
                    gameId is null ? "snow setup <game>   (installs it)" : $"snow setup {gameId}   (installs it)");
            }
        }

        static string? RunQuiet(string file, string arguments)
        {
            try
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, arguments)
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
                if (p is null) return null;
                var output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(15000);
                return p.ExitCode == 0 ? output.Split('\n')[0] : null;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
        }

        static bool HasLib(bool is32, string pattern) =>
            (is32 ? CliArrays.LibDirs32 : CliArrays.LibDirs64)
            .Any(d => Directory.Exists(d) && Directory.EnumerateFiles(d, pattern).Any());
    }

    internal async Task<int> PunkBusterCommandAsync(string[] args)
    {
        var named = args.Skip(1).Any(a => !a.StartsWith('-'));
        var (alias, dirArg) = CliSupport.ParseGameAndDir(args);
        if (named && alias is null)
        {
            (var inFolder, alias, dirArg) = await gameArgument.ResolveAsync(args);
            if (inFolder is null) return 1;
        }
        var aliases = named ? new[] { alias! } : new[] { "bf3", "bf4", "bfh" };
        if (named && PunkBuster.Abbreviation(alias!) is null)
        {
            Console.Error.WriteLine($"'{alias}' has no PunkBuster. It's used by: bf3, bf4, bfh");
            return 2;
        }
        var games = new List<(GameProfile Profile, string Dir)>();
        foreach (var a in aliases)
        {
            var profile = await gameResolver.ResolveAsync(a, ConsoleReporter.Instance);
            var install = profile is null ? null : locator.Locate(profile, named ? dirArg : null);
            if (profile is null || install is null)
            {
                if (named) { Console.Error.WriteLine($"{profile?.DisplayName ?? a} isn't installed. Pass its folder: snow punkbuster {a} <dir>"); return 1; }
                continue;
            }
            games.Add((profile, install.InstallDir));
        }
        if (games.Count == 0) { Console.WriteLine("No game with PunkBuster (BF3, BF4, Hardline) is installed."); return 0; }
        var ok = true;
        foreach (var group in games.GroupBy(PrefixOf, StringComparer.Ordinal))
        {
            using var wineScope = wine.ForGame(group.First().Profile.Id);
            if (wine.IsNeeded && !await prefix.EnsureAsync(ConsoleReporter.Instance)) return 1;
            ok &= await punkBuster.RunAsync(group.ToList(), ConsoleReporter.Instance);
        }
        return ok ? 0 : 1;
    }

    private string PrefixOf((GameProfile Profile, string Dir) game)
    {
        using var wineScope = wine.ForGame(game.Profile.Id);
        return wine.Prefix;
    }

    internal static IEnumerable<string> RunnerLines(Snow.Core.Platform.WineRunner runner, string? proton, string? wine)
    {
        switch (runner)
        {
            case Snow.Core.Platform.WineRunner.Umu:
                yield return $"proton  = {proton ?? $"{Snow.Core.Platform.Umu.GeProton} (default: newest, fetched by umu)"}";
                break;
            case Snow.Core.Platform.WineRunner.Proton:
                yield return $"proton  = {proton ?? "(not set)"}";
                break;
            default:
                if (wine is not null) yield return $"wine    = {wine}";
                break;
        }
    }
}
