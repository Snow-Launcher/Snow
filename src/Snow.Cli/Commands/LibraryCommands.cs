namespace Snow.Cli;

internal sealed class LibraryCommands(SnowSession session, GameResolver gameResolver, LibraryService libraryService, InstallLocator locator, EaPlayMembership eaPlay)
{
    internal async Task<int> EntitlementsAsync(string[] args)
    {
        var token = await session.GetAccessTokenAsync();
        if (token is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }
        var group = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-'));
        try
        {
            using var sal = new SalGraphQlClient(token);
            var ents = await new SdkEntitlementsService(sal).GetAsync(group, CancellationToken.None);
            Console.WriteLine($"Entitlements ({ents.Count}){(group is null ? "" : $" in group {group}")}:");
            var names = new Dictionary<string, string>();
            if (args.Contains("--names"))
            {
                var content = new ContentService(sal);
                foreach (var chunk in ents.Select(e => e.ItemId).Where(i => !string.IsNullOrEmpty(i)).Distinct().Chunk(50))
                {
                    var arr = await content.GetLegacyCatalogRawAsync(chunk!, null, CancellationToken.None);
                    if (arr.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    foreach (var o in arr.EnumerateArray())
                    {
                        string S(string n) => o.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
                        names[S("offerId")] = $"{S("displayName")} [{S("displayType")}/{S("basePlatform")}]";
                    }
                }
            }
            foreach (var e in ents.OrderBy(e => e.GroupName).ThenBy(e => e.ItemId))
                Console.WriteLine($"  {e.ItemId,-28} tag={e.EntitlementTag,-26} group={e.GroupName,-22} type={e.EntitlementType}"
                    + (names.TryGetValue(e.ItemId ?? "", out var n) ? "  " + n : ""));
        }
        catch (Exception ex) { Console.Error.WriteLine($"Entitlements query failed: {ex.Message}"); return 1; }
        return 0;
    }

    internal async Task<int> CatalogAsync(string[] args)
    {
        var token = await session.GetAccessTokenAsync();
        if (token is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }

        using var sal = new SalGraphQlClient(token);
        var content = new ContentService(sal);

        var offerIds = new List<string>();
        if (args.Length > 1 && !args[1].StartsWith('-'))
        {
            offerIds.Add(args[1]);
        }
        else
        {
            var owned = await new EntitlementService(sal).GetOwnedGamesAsync(CancellationToken.None);
            offerIds.AddRange(owned
                .Where(g => (g.GameSlug ?? "").StartsWith("battlefield", StringComparison.OrdinalIgnoreCase))
                .Select(g => g.OfferId));
        }
        if (offerIds.Count == 0) { Console.Error.WriteLine("No offers to query. Pass one: snow debug catalog <offerId>"); return 1; }

        if (args.Contains("--raw"))
        {
            var locale = CliSupport.ValueAfter(args, "--language") ?? CliSupport.ValueAfter(args, "--locale");
            var arr = await content.GetLegacyCatalogRawAsync(offerIds, locale, CancellationToken.None);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(arr,
                CliJson.Indented));
            return 0;
        }

        var catalog = new GameCatalog(content);
        foreach (var offerId in offerIds)
        {
            var e = await catalog.ResolveAsync(offerId, CancellationToken.None);
            if (e is null) { Console.WriteLine($"{offerId}: (no catalog entry)"); continue; }

            var bl = Snow.LocalServer.Battlelog.BattlelogGames.ByMasterTitleId(e.MasterTitleId);
            var proc = Path.GetFileNameWithoutExtension(e.ExecutableName);
            Console.WriteLine($"{e.OfferId}");
            Console.WriteLine($"    displayName   = {e.DisplayName}");
            Console.WriteLine($"    contentId     = {e.ContentId}");
            Console.WriteLine($"    masterTitleId = {e.MasterTitleId}");
            Console.WriteLine($"    exe / process = {e.ExecutableName} / {proc}");
            Console.WriteLine($"    registry      = HKLM\\{e.RegistryKey}  ->  [{e.RegistryValue}]");
            Console.WriteLine($"    installDir    = {e.InstallationDirectory}");
            Console.WriteLine($"    launchArgs    = {(e.ExecuteParameters.Length == 0 ? "(none)" : e.ExecuteParameters)}");
            Console.WriteLine($"    battlelog     = {(bl is null ? "(not streamed by Snow)" : $"tag={bl.Tag}  pipe={bl.PipeName}")}");
        }
        return 0;
    }

    internal async Task<int> ListGamesAsync(string[] args)
    {
        var library = libraryService;
        try
        {
            if (args.Contains("--dlc"))
            {
                var dlcs = await library.GetOwnedExtraContentAsync();
                PrintOwned("Owned DLCs", dlcs, await EaPlayUntilAsync(dlcs));
                return 0;
            }
            var all = await library.GetAsync();
            if (all.Owned.Count == 0) { Console.WriteLine("No owned PC games returned for this account."); return 0; }
            PrintOwned("Owned games", all.Owned, await EaPlayUntilAsync(all.Owned));
            if (all.OtherStoresError is { } error) Console.Error.WriteLine($"(Couldn't check for games from other stores: {error})");
            if (all.OtherStores.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine($"Bought on Steam ({all.OtherStores.Count}) - EA serves these too: snow download <name>");
                foreach (var g in all.OtherStores.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"  {g.Name}");
                    Console.WriteLine($"      offerId={g.OfferId}  group={(g.GroupName.Length > 0 ? g.GroupName : "?")}  slug={g.Slug}{(g.SlugGuessed ? " (guessed from the name: EA has no store page for it)" : "")}");
                }
            }
            return 0;
        }
        catch (NotSignedInException ex) { Console.Error.WriteLine(ex.Message); return 1; }

        async Task<DateTimeOffset?> EaPlayUntilAsync(IReadOnlyList<OwnedGame> games) =>
            games.Any(g => g.IsVault) && session.Store.GetActiveId() is { } accountId
                ? EaPlayAccess.Until(games, await eaPlay.GetAsync(accountId))
                : null;

        static void PrintOwned(string title, IReadOnlyList<OwnedGame> games, DateTimeOffset? eaPlayUntil)
        {
            Console.WriteLine($"{title} ({games.Count}):");
            var ended = EaPlayAccess.Ended(eaPlayUntil, DateTimeOffset.UtcNow);
            foreach (var g in games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            {
                var tag = !g.IsVault ? "" : ended || !g.IsEntitled ? $"  [{EaPlayAccess.EndedStatus}]" : $"  [{EaPlayAccess.Tag}]";
                Console.WriteLine($"  {g.Name}{tag}{(g.Downloadable ? "" : "  (not downloadable)")}");
                Console.WriteLine($"      offerId={g.OfferId}  slug={g.GameSlug ?? "?"}  type={g.GameType ?? "?"}");
            }
        }
    }

    internal async Task<int> ArtAsync(string[] args)
    {
        var outRoot = CliSupport.ValueAfter(args, "--out") ?? LibraryService.DefaultArtDirectory;
        var rawSlug = CliSupport.ValueAfter(args, "--slug");
        var query = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-') && a != CliSupport.ValueAfter(args, "--out") && a != rawSlug);
        var library = libraryService;
        try
        {
            var targets = rawSlug is not null
                ? new[] { new ArtTarget(rawSlug, rawSlug) }
                : await library.FindArtTargetsAsync(query, ConsoleReporter.Instance);
            if (targets is null) { Console.Error.WriteLine($"No owned game matches '{query}'. See: snow games"); return 1; }

            var failed = 0;
            foreach (var target in targets)
            {
                if (args.Contains("--json"))
                {
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(await library.GetArtRawAsync(target.Slug),
                        CliJson.Indented));
                    continue;
                }
                try
                {
                    var (saved, bad) = await library.SaveArtAsync(target, outRoot, ConsoleReporter.Instance);
                    failed += bad;
                    Console.WriteLine(saved.Count == 0 && bad == 0
                        ? $"{target.Name}: the store has no artwork for it."
                        : $"{target.Name}: {string.Join(", ", saved.Select(Path.GetFileName))}  ({Path.Combine(outRoot, target.Slug)})");
                }
                catch (Exception ex) when (ex is not NotSignedInException) { Console.Error.WriteLine($"{target.Name}: {ex.Message}"); failed++; }
            }
            return failed == 0 ? 0 : 1;
        }
        catch (NotSignedInException ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    internal async Task<int> SalCommandAsync(string[] args)
    {
        var token = await session.GetAccessTokenAsync();
        if (token is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }
        var varsArg = CliSupport.ValueAfter(args, "--vars");
        var persisted = CliSupport.ValueAfter(args, "--persisted");
        var queryArg = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && a != varsArg && a != persisted);
        if (queryArg is null) { Console.Error.WriteLine("Usage: snow debug sal <query|@file.gql> [--vars json] [--persisted operationName]"); return 2; }
        var query = queryArg.StartsWith('@') ? File.ReadAllText(queryArg[1..]) : queryArg;
        using var vars = varsArg is null ? null : System.Text.Json.JsonDocument.Parse(varsArg);

        using var sal = new SalGraphQlClient(token);
        try
        {
            var data = persisted is null
                ? await sal.RawQueryAsync(query, vars?.RootElement, CancellationToken.None)
                : await sal.QueryAsync(persisted, query, (object?)vars?.RootElement ?? new { }, CancellationToken.None);
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(data, CliJson.Indented));
            return 0;
        }
        catch (SalGraphQlException ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    internal async Task<int> BattlelogGetAsync(string[] args)
    {
        var token = await session.GetAccessTokenAsync();
        if (args.Length < 2) { Console.Error.WriteLine("Usage: snow debug battlelog </bf3/...> [--xhr]"); return 2; }
        if (token is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }
        using var bl = await BattlelogSession.CreateAsync(token, CancellationToken.None);
        Console.WriteLine(args.Contains("--xhr")
            ? await bl.GetXhrAsync(args[1], CancellationToken.None)
            : await bl.GetAjaxAsync(args[1], CancellationToken.None));
        return 0;
    }

    internal async Task<int> LocateAsync(string[] args)
    {
        var (alias, dirArg) = CliSupport.ParseGameAndDir(args);
        var profile = await gameResolver.ResolveAsync(alias, ConsoleReporter.Instance);
        if (profile is null) { Console.Error.WriteLine($"Could not resolve '{alias}' (sign in, or confirm it's owned)."); return 1; }
        var found = locator.Locate(profile, dirArg);
        var copy = found is null && dirArg is null ? locator.FindCopy(profile) : null;
        Console.WriteLine(found is not null
            ? $"{profile.DisplayName} found: {found.InstallDir}" + FromOtherLauncher(found.InstallDir) +
              (found.NeedsSetup ? $"\n  Not set up in its Wine prefix yet. Run: snow setup {profile.Id}" : "") +
              (found.UpdateUnfinished ? $"\n  Its last update didn't finish. Run: snow update {profile.Id}" : "")
            : copy is not null
                ? $"{profile.DisplayName} isn't installed for Snow, but a copy is in {copy.InstallDir}" + FromOtherLauncher(copy.InstallDir) +
                  $"\n  Use it (downloads only what's missing or broken, then sets it up): snow download {profile.Id} --out \"{copy.InstallDir}\""
                : $"{profile.DisplayName} install not found. Pass a directory: snow locate {profile.Id} <dir>");
        return found is null ? 1 : 0;
    }

    private string FromOtherLauncher(string installDir) =>
        locator.OtherLauncherHolding(installDir) is { } other
            ? $"\n  Installed by {other.Launcher}" + (other.Prefix is { } prefix ? $", Wine prefix {prefix}" : "")
            : "";
}
