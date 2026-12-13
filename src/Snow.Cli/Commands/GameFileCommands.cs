namespace Snow.Cli;

internal sealed class GameFileCommands(SnowSession session, GameResolver gameResolver, LibraryService libraryService, InstallService installService,
    OfferDownloader downloader, GameUpdates updates, GameLanguageFiles languageFiles,
    InstallLocator locator, PrefixSetup prefix, GameUninstall uninstall, GameMove move, ISettingsStore settingsStore)
{
    internal async Task<int> DownloadInfoAsync(string[] args)
    {
        var accessToken = await session.GetAccessTokenAsync();
        if (accessToken is null)
        {
            Console.Error.WriteLine("Not signed in. Run: snow login");
            return 1;
        }

        using var sal = new SalGraphQlClient(accessToken);
        var entitlements = new EntitlementService(sal);
        var content = new ContentService(sal);

        string offerId;
        string label;
        if (args.Length > 1 && !args[1].StartsWith('-'))
        {
            offerId = args[1];
            label = offerId;
        }
        else
        {
            var bf3 = await entitlements.FindBattlefield3Async(CancellationToken.None);
            if (bf3 is null)
            {
                Console.Error.WriteLine("Battlefield 3 is not owned by this account. Pass an offerId: snow debug download-info <offerId>");
                return 1;
            }
            offerId = bf3.OfferId;
            label = bf3.Name;
        }

        Console.WriteLine($"{label}  (offerId={offerId})");

        var builds = await content.GetBuildsAsync(offerId, CancellationToken.None);
        if (builds.Count == 0)
        {
            Console.WriteLine("  No builds available.");
            return 1;
        }
        var wanted = CliSupport.ValueAfter(args, "--build");
        var chosen = PickBuild(builds, wanted);
        if (chosen is null) { Console.Error.WriteLine($"No build matches '{wanted}'."); return 1; }
        Console.WriteLine($"  builds: {builds.Count}  ({(wanted is null ? "live build" : "build " + wanted)} selected)");
        foreach (var build in builds)
            Console.WriteLine($"    {build.DownloadType ?? "?",-10} version={build.GameVersion ?? "?"} live={build.BuildLiveDate ?? "?"} buildId={build.BuildId}");
        Console.WriteLine($"  {(chosen.IsLive ? "liveBuild" : "build")}: version={chosen.GameVersion ?? "?"} date={chosen.BuildLiveDate ?? "?"}");
        Console.WriteLine($"  buildId: {chosen.BuildId}");

        var location = await content.GetDownloadUrlAsync(offerId, chosen.BuildId, CancellationToken.None);
        if (location is null)
        {
            Console.WriteLine("  downloadUrl: (none returned)");
            return 1;
        }
        Console.WriteLine($"  downloadUrl: {RedactVerify(location.Url)}");
        if (location.SyncUrl is not null) Console.WriteLine($"  syncUrl: {RedactVerify(location.SyncUrl)}");
        return 0;
    }

    private static string RedactVerify(string url)
    {
        var i = url.IndexOf("verify=", StringComparison.OrdinalIgnoreCase);
        return i < 0 ? url : url[..(i + "verify=".Length)] + "<redacted>";
    }

    internal async Task<int> DownloadListAsync(string[] args)
    {
        var accessToken = await session.GetAccessTokenAsync();
        if (accessToken is null)
        {
            Console.Error.WriteLine("Not signed in. Run: snow login");
            return 1;
        }

        using var sal = new SalGraphQlClient(accessToken);
        var entitlements = new EntitlementService(sal);
        var content = new ContentService(sal);

        string offerId, label;
        if (args.Length > 1 && !args[1].StartsWith('-'))
        {
            offerId = args[1];
            label = offerId;
        }
        else
        {
            var bf3 = await entitlements.FindBattlefield3Async(CancellationToken.None);
            if (bf3 is null)
            {
                Console.Error.WriteLine("Battlefield 3 is not owned by this account. Pass an offerId: snow debug download-list <offerId>");
                return 1;
            }
            offerId = bf3.OfferId;
            label = bf3.Name;
        }

        var wanted = CliSupport.ValueAfter(args, "--build");
        var chosen = PickBuild(await content.GetBuildsAsync(offerId, CancellationToken.None), wanted);
        if (chosen is null) { Console.Error.WriteLine(wanted is null ? "No builds available for this offer." : $"No build matches '{wanted}'."); return 1; }
        if (wanted is not null) Console.WriteLine($"Build {chosen.GameVersion ?? "?"} ({(chosen.IsLive ? "live" : chosen.BuildLiveDate ?? "never released")})");
        var location = await content.GetDownloadUrlAsync(offerId, chosen.BuildId, CancellationToken.None);
        if (location is null) { Console.Error.WriteLine("No download URL returned."); return 1; }

        Console.WriteLine($"{label}: reading archive index ...");
        var zip = new RemoteZipArchive(location.Url);
        var entries = await zip.ReadEntriesAsync(CancellationToken.None);

        var files = entries.Where(e => !e.IsDirectory).ToList();
        long totalUncomp = files.Sum(e => e.UncompressedSize);
        long totalComp = files.Sum(e => e.CompressedSize);
        var deflate = files.Count(e => e.Method == ZipEntry.MethodDeflate);
        var stored = files.Count(e => e.Method == ZipEntry.MethodStored);

        Console.WriteLine($"  archive size : {CliSupport.Human(zip.TotalSize)}");
        Console.WriteLine($"  entries      : {entries.Count}  ({files.Count} files)");
        Console.WriteLine($"  uncompressed : {CliSupport.Human(totalUncomp)}   compressed: {CliSupport.Human(totalComp)}");
        Console.WriteLine($"  compression  : deflate={deflate}  stored={stored}");
        Console.WriteLine("  first files  :");
        foreach (var e in files.Take(args.Contains("--all") ? int.MaxValue : 20))
        {
            Console.WriteLine($"    {CliSupport.Human(e.UncompressedSize),10}  {e.Name}");
        }
        if (files.Count > 20) Console.WriteLine($"    ... and {files.Count - 20} more");
        return 0;
    }

    private static GameBuild? PickBuild(IReadOnlyList<GameBuild> builds, string? wanted) =>
        BuildChoice.Find(builds, wanted ?? BuildChoice.Live) is [var first, ..] ? first : null;

    private async Task<(string? BuildId, int Exit)> ChooseBuildAsync(string offerId, string label, string? wanted)
    {
        using var sal = await session.CreateSalAsync(CancellationToken.None) ?? throw new NotSignedInException();
        var content = new ContentService(sal);
        var builds = await content.GetBuildsAsync(offerId, CancellationToken.None);
        static void List(IEnumerable<GameBuild> some)
        {
            foreach (var b in some) Console.WriteLine($"  {b.GameVersion ?? "-",-16} {(b.IsLive ? "newest" : b.BuildLiveDate?.Split('T')[0] ?? "-"),-12} {BuildChoice.ShortId(b)}");
        }
        if (wanted is null || wanted.StartsWith('-'))
        {
            Console.WriteLine($"{label}, {builds.Count} builds:");
            List(builds);
            Console.WriteLine("Install one by its version, or by a part of its name: --build <version>. EA may have deleted some of them.");
            return (null, wanted is null ? 0 : 2);
        }
        var found = BuildChoice.Find(builds, wanted);
        if (found.Count == 0) { Console.Error.WriteLine($"No build matches '{wanted}'. The list: --build without a version."); return (null, 1); }
        if (found.Count > 1)
        {
            Console.Error.WriteLine($"{found.Count} builds match '{wanted}'; use a part of the name that only one has:");
            List(found);
            return (null, 2);
        }
        var chosen = found[0];
        if (wanted.Equals(BuildChoice.Live, StringComparison.OrdinalIgnoreCase)) return (BuildChoice.Live, 0);
        try
        {
            if (await content.GetDownloadUrlAsync(offerId, chosen.BuildId, CancellationToken.None) is { } location)
            {
                await new RemoteZipArchive(location.Url).ReadEntriesAsync(CancellationToken.None);
                return (chosen.BuildId, 0);
            }
            Console.Error.WriteLine($"{label}: EA gives no download for {BuildChoice.ShortId(chosen)}.");
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            Console.Error.WriteLine($"{label}: the files of {BuildChoice.ShortId(chosen)} can't be read; EA has probably deleted them ({ex.Message})");
        }
        return (null, 1);
    }

    internal async Task<int> DownloadAsync(string[] args)
    {
        var outDir = CliSupport.ValueAfter(args, "--out");
        int? max = int.TryParse(CliSupport.ValueAfter(args, "--max"), out var m) ? m : null;
        var jobs = int.TryParse(CliSupport.ValueAfter(args, "--jobs"), out var j) && j > 0 ? j : 16;
        var resume = !args.Contains("--no-resume");
        var verify = args.Contains("--verify");

        var accessToken = await session.GetAccessTokenAsync();
        if (accessToken is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }

        var flagValues = new[] { outDir, CliSupport.ValueAfter(args, "--max"), CliSupport.ValueAfter(args, "--jobs"), CliSupport.ValueAfter(args, "--only"), CliSupport.ValueAfter(args, "--dlc"),
            CliSupport.ValueAfter(args, "--language"), CliSupport.ValueAfter(args, "--languages"), CliSupport.ValueAfter(args, "--build") };
        var positional = args.Skip(1).Where(a => !a.StartsWith('-') && !flagValues.Contains(a)).ToList();
        var query = positional.FirstOrDefault() ?? KnownGames.Bf3.Alias;
        if (outDir is null && positional.Count > 1) outDir = positional[1];
        var profile = await gameResolver.ResolveAsync(query, ConsoleReporter.Instance);
        var offerId = profile?.OfferId is { Length: > 0 } owned ? owned : query;
        var label = profile?.DisplayName ?? offerId;
        if (profile is null && !query.Contains(':') && !query.StartsWith("Origin.", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"Could not resolve '{query}' (not owned? see: snow games).");
            return 1;
        }

        var languageList = (CliSupport.ValueAfter(args, "--languages") ?? CliSupport.ValueAfter(args, "--language"))?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Snow.Core.Game.GameLanguage.Normalize).ToList();
        if (languageList is not null && languageList.Any(l => l is null)) { Console.Error.WriteLine("Languages look like en_US, de_DE."); return 2; }
        var settings = new DownloadSettings(jobs, resume, verify, CliSupport.ValueAfter(args, "--only")?.Replace('\\', '/'), max,
            languageList?.OfType<string>().ToList(), args.Contains("--all-languages"), WithDlcs: args.Contains("--with-dlc"));
        GameInstall? switched = null;
        if (args.Contains("--build"))
        {
            if (args.Contains("--dlc")) { Console.Error.WriteLine("--build is for the game itself, not for its DLCs."); return 2; }
            if (settings.Partial && outDir is null) { Console.Error.WriteLine("Name a folder for some files of another build, so they don't end up in the installed game."); return 2; }
            var (build, exit) = await ChooseBuildAsync(offerId, label, CliSupport.ValueAfter(args, "--build"));
            if (build is null) return exit;
            settings = settings with { Build = build };
            if (profile is not null && !settings.Partial)
                switched = outDir is null ? locator.Locate(profile, null) : locator.Validate(profile, Path.GetFullPath(outDir));
            if (switched is not null && (languageList is not null || settings.AllLanguages || settings.WithDlcs))
            {
                Console.Error.WriteLine($"{label} is installed in {switched.InstallDir} and keeps its languages and DLCs; leave those options out.");
                return 2;
            }
            if (switched is not null) Console.WriteLine($"Changing the build of {label} in {switched.InstallDir} ...");
        }
        var install = installService;
        using var progress = new ConsoleDownloadProgress();
        try
        {
            var dlcFilter = CliSupport.ValueAfter(args, "--dlc") is { } f && !f.StartsWith('-') ? f : null;
            if (profile is not null && !settings.Partial &&
                await CliSupport.QueueInHostAsync(new HostCommand(settings.Build is null ? "queue" : HostCommand.QueueBuild, Game: query,
                    Dir: switched?.InstallDir ?? (outDir is null ? null : Path.GetFullPath(outDir)), Build: settings.Build,
                    Job: args.Contains("--dlc") ? "dlc" : switched is not null ? "update" : "install", Languages: settings.Languages, AllLanguages: settings.AllLanguages,
                    Verify: verify, Filter: dlcFilter, WithDlcs: settings.WithDlcs), progress) is { } queued)
            {
                if (queued == 2 && settings.Build is not null) Console.Error.WriteLine("The running Snow is older than this command and can't install other builds. Update or quit it, then try again.");
                return queued;
            }
            if (switched is not null)
                return await updates.UpdateGameAsync(switched.Profile, switched.InstallDir, settings, ConsoleReporter.Instance, progress) ? 0 : 1;
            if (args.Contains("--dlc"))
            {
                if (profile is null) { Console.Error.WriteLine("Name the game: snow download <game> --dlc [name]"); return 2; }
                return await install.InstallDlcsAsync(profile, outDir, dlcFilter, settings, ConsoleReporter.Instance, progress) ? 0 : 1;
            }
            if (profile is not null)
                return await install.InstallGameAsync(profile, outDir, settings, ConsoleReporter.Instance, progress) ? 0 : 1;

            if (outDir is null)
            {
                Console.Error.WriteLine("Usage: snow download <offerId> <folder>   (an offer id needs a folder)");
                return 2;
            }
            if (!await prefix.EnsureAsync(ConsoleReporter.Instance)) return 1;
            return await downloader.DownloadOfferAsync(offerId, label, outDir, settings, ConsoleReporter.Instance, progress) is null ? 1 : 0;
        }
        catch (NotSignedInException ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    internal async Task<int> DlcListAsync(string[] args)
    {
        var accessToken = await session.GetAccessTokenAsync();
        if (accessToken is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }
        var (alias, dirArg) = CliSupport.ParseGameAndDir(args);
        var profile = await gameResolver.ResolveAsync(alias, ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"Could not resolve '{alias}' (sign in, or confirm it's owned)."); return 1; }
        var install = locator.Locate(profile, dirArg);
        var gameDir = install?.InstallDir ?? locator.DefaultDirectory(profile, settingsStore.Load().GamesDir);

        var dlcs = await libraryService.FindDlcsAsync(profile, gameDir);
        if (dlcs.Count == 0) { Console.WriteLine($"No downloadable DLCs owned for {profile.DisplayName}."); return 0; }
        Console.WriteLine($"{profile.DisplayName} DLCs ({dlcs.Count}):");
        foreach (var status in dlcs)
            Console.WriteLine($"  {(status.InBase ? "in the game  " : status.Installed ? "installed    " : "not installed")}  {status.Dlc.Name}   (slug: {status.Dlc.GameSlug})");
        if (install is null) Console.WriteLine($"{profile.DisplayName} itself isn't installed: snow download {profile.Id}");
        else if (dlcs.Any(d => !d.Installed)) Console.WriteLine($"Install them: snow download {profile.Id} --dlc [name]");
        return 0;
    }

    internal async Task<int> TouchupAsync(string[] args)
    {
        var token = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null;
        string? dir;
        string? gameId = null;
        if (token is not null && Snow.Core.Game.KnownGames.ByAlias(token) is not null)
        {
            var prof = await gameResolver.ResolveAsync(token, ConsoleReporter.Instance);
            gameId = prof?.Id;
            dir = prof is null ? null : locator.Locate(prof, null)?.InstallDir;
            if (dir is null)
            {
                Console.Error.WriteLine($"{token} install not found. Pass its folder: snow touchup <dir>");
                return 1;
            }
        }
        else if (token is not null)
        {
            dir = token;
        }
        else
        {
            var bf3 = await gameResolver.ResolveAsync("bf3", ConsoleReporter.Instance);
            dir = bf3 is null ? null : locator.Locate(bf3, null)?.InstallDir;
        }
        if (dir is null)
        {
            Console.Error.WriteLine("Usage: snow touchup <game|dir> [--language l] [--dry-run]");
            return 2;
        }
        var fullDir = Path.GetFullPath(dir);
        var locale = CliSupport.ValueAfter(args, "--language") ?? CliSupport.ValueAfter(args, "--locale") ?? "en_US";

        var command = GameTouchup.Resolve(fullDir, locale);
        if (command is null)
        {
            Console.Error.WriteLine($"No touchup manifest (__Installer/installerdata.xml) found in {fullDir}.");
            return 1;
        }

        if (args.Contains("--dry-run"))
        {
            Console.WriteLine($"Touchup for {fullDir}:");
            Console.WriteLine($"  exe : {command.ExecutablePath}");
            Console.WriteLine($"  args: {command.Arguments}");
            Console.WriteLine("Dry run — not executed. Remove --dry-run to run it" + (OperatingSystem.IsWindows() ? " (will prompt for admin)." : "."));
            return 0;
        }
        using var wineScope = Snow.Core.Platform.Wine.ForGame(gameId);
        return await GameSetup.RunTouchupAsync(fullDir, locale, ConsoleReporter.Instance) ? 0 : 1;
    }

    internal async Task<int> LanguageCommandAsync(string[] args)
    {
        var resolver = gameResolver;
        var settings = settingsStore.Load();
        if (args.Length >= 3)
        {
            var profile = await resolver.ResolveAsync(args[1], ConsoleReporter.Instance);
            if (profile is null) { Console.Error.WriteLine($"No game '{args[1]}' (see: snow games)."); return 1; }
            if (args[2].ToLowerInvariant() is "default" or "reset" or "system")
            {
                settingsStore.Update(s =>
                {
                    var languages = new Dictionary<string, string>(s.GameLanguages, StringComparer.OrdinalIgnoreCase);
                    languages.Remove(profile.Id);
                    return s with { GameLanguages = languages };
                });
                Console.WriteLine($"{profile.DisplayName}: your default language again.");
                return 0;
            }
            var install = locator.Locate(profile, null);
            if (string.Equals(args[2], "prune", StringComparison.OrdinalIgnoreCase))
            {
                if (install is null) { Console.Error.WriteLine($"{profile.DisplayName} isn't installed."); return 1; }
                var keep = new[] { settings.LanguageFor(profile, install.InstallDir) };
                var files = GameLanguageFiles.LanguageFilesToPrune(install.InstallDir, keep);
                if (files.Count == 0) { Console.WriteLine($"{profile.DisplayName} has no other languages on disk."); return 0; }
                var size = DiskSpace.Human(files.Sum(f => f.Length));
                if (!args.Contains("--yes"))
                {
                    if (args.Contains("--list"))
                        foreach (var f in files.OrderBy(f => f.FullName, StringComparer.Ordinal))
                            Console.WriteLine($"  {Path.GetRelativePath(install.InstallDir, f.FullName)}  ({DiskSpace.Human(f.Length)})");
                    Console.WriteLine($"{profile.DisplayName}: {files.Count} files of other languages than {keep[0]} ({size}). Delete them: snow languages {args[1]} prune --yes");
                    return 0;
                }
                if (GameLauncher.IsAnyRunningUnder(install.InstallDir)) { Console.Error.WriteLine($"{profile.DisplayName} is running; close it first."); return 1; }
                Console.WriteLine($"Freed {DiskSpace.Human(GameLanguageFiles.PruneLanguages(install.InstallDir, keep))}; {profile.DisplayName} keeps {keep[0]}.");
                return 0;
            }
            if (Snow.Core.Game.GameLanguage.Normalize(args[2]) is not { } locale) { Console.Error.WriteLine($"'{args[2]}' isn't a language (like en_US, de_DE)."); return 2; }
            var available = install is null ? Array.Empty<string>() : Snow.Core.Game.GameLanguage.Available(install.InstallDir);
            if (available.Count > 0 && !available.Contains(locale, StringComparer.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"{profile.DisplayName} has no {locale}. It has: {string.Join(", ", available)}");
                return 1;
            }
            if (install is not null && !Snow.Core.Game.GameLanguage.Installed(install.InstallDir).Contains(locale, StringComparer.OrdinalIgnoreCase))
            {
                using var progress = new ConsoleDownloadProgress();
                if (!await languageFiles.AddLanguageAsync(profile, install.InstallDir, locale, new DownloadSettings(), ConsoleReporter.Instance, progress))
                    return 1;
            }
            settingsStore.Update(s => s with { GameLanguages = new Dictionary<string, string>(s.GameLanguages, StringComparer.OrdinalIgnoreCase) { [profile.Id] = locale } });
            if (install is not null && !string.Equals(Snow.Core.Game.GameLanguage.Current(profile), locale, StringComparison.OrdinalIgnoreCase) &&
                !Snow.Core.Game.GameLanguage.Set(profile, locale))
                Console.Error.WriteLine($"Couldn't set {locale} in {profile.DisplayName}'s registry; Snow still starts it in {locale}.");
            Console.WriteLine($"{profile.DisplayName}: {locale} (from its next start).");
            return 0;
        }

        var profiles = (await libraryService.InstalledGamesAsync()).Select(g => g.Profile).ToList();
        var (defaultLocale, defaultSource) = settings.Language is { } chosen ? (chosen, "your default") : (Snow.Core.Game.GameLanguage.SystemLocale(), "the system's");
        Console.WriteLine($"Default (for games not set up yet): {defaultLocale} ({defaultSource}). Change it: snow settings language <locale|system>");
        var shown = 0;
        foreach (var profile in profiles.OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            if (locator.Locate(profile, null) is not { } install) continue;
            var (wanted, source) = settings.LanguageSource(profile);
            var locale = settings.LanguageFor(profile, install.InstallDir);
            var available = Snow.Core.Game.GameLanguage.Available(install.InstallDir);
            var onDisk = Snow.Core.Game.GameLanguage.Installed(install.InstallDir);
            var note = locale.Equals(wanted, StringComparison.OrdinalIgnoreCase) ? source
                : available.Contains(wanted, StringComparer.OrdinalIgnoreCase) ? $"{wanted} not downloaded" : $"has no {wanted}";
            var languages = available.Count == 0 ? "" : onDisk.Count >= available.Count ? $"   (all {available.Count} languages on disk)" : $"   ({onDisk.Count} of {available.Count} languages on disk)";
            Console.WriteLine($"  {profile.DisplayName,-40} {locale,-6}  {note}{languages}");
            shown++;
        }
        if (shown == 0) Console.WriteLine("  No installed games found.");
        Console.WriteLine("One game: snow languages <game> <locale | default>   Free space: snow languages <game> prune");
        return 0;
    }

    internal async Task<int> UpdateCommandAsync(string[] args)
    {
        var service = updates;
        var name = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-'));
        IReadOnlyList<GameInstall> games;
        if (name is not null)
        {
            var profile = await gameResolver.ResolveAsync(name, ConsoleReporter.Instance);
            if (profile is null) { Console.Error.WriteLine($"No game '{name}' (see: snow games)."); return 1; }
            if (locator.Locate(profile, null) is not { } one) { Console.Error.WriteLine($"{profile.DisplayName} isn't installed."); return 1; }
            games = new[] { one };
        }
        else games = await libraryService.InstalledGamesAsync();
        if (games.Count == 0) { Console.WriteLine("No installed games."); return 0; }

        var failed = 0;
        var found = new List<UpdateNotice>();
        foreach (var game in games)
        {
            if (string.IsNullOrEmpty(game.Profile.OfferId)) continue;
            if (args.Contains("--check"))
            {
                Console.Write($"  {game.Profile.DisplayName,-40} ");
                var check = await service.CheckUpdateAsync(game.Profile, game.InstallDir);
                if (check.State == UpdateState.Available) found.Add(new UpdateNotice(game.Profile.Id, game.Profile.DisplayName, check.Installed, check.Live));
                Console.WriteLine(check.State switch
                {
                    UpdateState.UpToDate when check.Pinned => $"stays at {check.Installed ?? "its build"} (newest: snow download {game.Profile.Id} --build {BuildChoice.Live})",
                    UpdateState.UpToDate => $"up to date{(check.Live is { } v ? $" ({v})" : "")}",
                    UpdateState.Available => $"update available: {(check.Installed is { } from && check.Live is { } to && from != to ? $"{from} -> {to}" : check.Detail)}" +
                                             (check.Installed is { } f2 && check.Live is { } t2 && f2 != t2 && check.Dlcs.Count > 0 ? $" (+ DLC: {string.Join(", ", check.Dlcs.Select(d => d.Dlc.Name))})" : ""),
                    _ => check.Detail ?? "unknown",
                });
                if (args.Contains("--verbose"))
                {
                    foreach (var file in check.DifferingFiles) Console.WriteLine($"      {file}");
                    if (check.State == UpdateState.Available && !check.BaseUpToDate && check.DifferingFiles.Count == 0)
                    {
                        if (await service.ChangesAsync(game.Profile, game.InstallDir) is not { } changes)
                            Console.WriteLine("      (the files your build had aren't known, so the update checks every file)");
                        else
                        {
                            Console.WriteLine($"      {changes.Files.Count} of {changes.Total} files change, about {DiskSpace.Human(changes.DownloadBytes)} to download:");
                            foreach (var (file, size) in changes.Files) Console.WriteLine($"        {file}  ({DiskSpace.Human(size)})");
                        }
                    }
                }
                continue;
            }
            using var progress = new ConsoleDownloadProgress();
            if (await CliSupport.QueueInHostAsync(new HostCommand("queue", Game: game.Profile.Id, Job: "update", Verify: args.Contains("--verify")), progress) is { } queued)
            {
                if (queued != 0) failed++;
                continue;
            }
            if (!await service.UpdateGameAsync(game.Profile, game.InstallDir, new DownloadSettings(Verify: args.Contains("--verify")), ConsoleReporter.Instance, progress))
                failed++;
        }
        if (args.Contains("--check"))
        {
            if (name is null) UpdateWatch.Record(found);
            Console.WriteLine("Update: snow update [game]");
        }
        return failed == 0 ? 0 : 1;
    }

    internal async Task<int> RemoveGameAsync(string[] args)
    {
        var name = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-'));
        if (name is null) { Console.Error.WriteLine("Usage: snow remove <game> [--yes]"); return 2; }
        var profile = await gameResolver.ResolveAsync(name, ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"No game '{name}' (see: snow games)."); return 1; }
        if (locator.Locate(profile, null) is not { } install) { Console.Error.WriteLine($"{profile.DisplayName} isn't installed."); return 1; }
        var plan = uninstall.Plan(install);
        if (!args.Contains("--yes"))
        {
            Console.WriteLine($"Uninstalling {profile.DisplayName} would:");
            if (plan.Uninstaller is not null) Console.WriteLine("  run its uninstaller (EA's Cleanup)");
            Console.WriteLine($"  delete {plan.Dir} ({DiskSpace.Human(plan.Bytes)}, DLCs included)");
            Console.WriteLine($"  remove {plan.RegistryKeys.Count} registry key(s) that point at it");
            Console.WriteLine($"Do it: snow remove {name} --yes");
            return 0;
        }
        return await uninstall.RunAsync(plan, ConsoleReporter.Instance) ? 0 : 1;
    }

    internal async Task<int> MoveAsync(string[] args)
    {
        var words = args.Skip(1).Where(a => !a.StartsWith('-')).ToList();
        if (words.Count < 2) { Console.Error.WriteLine("Usage: snow move <game> <folder>"); return 2; }
        var profile = await gameResolver.ResolveAsync(words[0], ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"No game '{words[0]}' (see: snow games)."); return 1; }
        if (locator.Locate(profile, null) is not { } install) { Console.Error.WriteLine($"{profile.DisplayName} isn't installed."); return 1; }
        var target = words[1].StartsWith("~/", StringComparison.Ordinal)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), words[1][2..]) : words[1];
        var destination = GameMove.Destination(install, target);
        Console.WriteLine($"Moving {profile.DisplayName}: {install.InstallDir} -> {destination}");
        return await move.RunAsync(install, destination, ConsoleReporter.Instance) ? 0 : 1;
    }

    internal async Task<int> RepairAsync(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("Usage: snow repair <game>"); return 2; }
        var profile = await gameResolver.ResolveAsync(args[1], ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"No game '{args[1]}' (see: snow games)."); return 1; }
        if (locator.Locate(profile, null) is not { } install) { Console.Error.WriteLine($"{profile.DisplayName} isn't installed."); return 1; }
        using var progress = new ConsoleDownloadProgress();
        if (await CliSupport.QueueInHostAsync(new HostCommand("queue", Game: profile.Id, Job: "repair"), progress) is { } queued) return queued;
        return await updates.RepairAsync(profile, install.InstallDir, ConsoleReporter.Instance, progress) ? 0 : 1;
    }
}
