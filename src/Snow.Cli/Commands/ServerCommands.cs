namespace Snow.Cli;

internal sealed class ServerCommands(LaunchServiceFactory launchFactory, ServerBrowser serverBrowser, LaunchCommands launch)
{
    internal async Task<int> ServersCommandAsync(string[] args)
    {
        var valued = new[] { "--player", "--mode", "--map", "--region", "--free", "--sort", "--pw", "--password" };
        var words = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (valued.Contains(args[i])) { i++; continue; }
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) words.Add(args[i]);
        }
        var first = words.FirstOrDefault()?.ToLowerInvariant();
        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);

        switch (first)
        {
            case "show":
            case "join":
                return await ShowOrJoinAsync(first == "join", words, args, cts.Token);
            case "fav":
            case "favs":
            case "favorites":
            case "favourites":
                return await FavoritesAsync(words, cts.Token);
            case "recent":
                return await ShowBookmarksAsync(serverBrowser, "recently played", ServerBookmarks.Recent, cts.Token);
        }

        if (first is null || !ServerBrowser.Games.Contains(first))
        {
            Console.Error.WriteLine("""
                Usage: snow servers <bf3|bf4|bfh|bf1|bfv|vu> [text] [--mode m] [--map m] [--region eu|nam|..] [--free n]
                                    [--empty] [--no-password] [--ranked] [--pb] [--friends] [--sort players|name|map|ping] [--all]
                       snow servers show <number|id>        snow servers join <number|id> [--password p] [--spectate]
                       snow servers fav [add|remove <number|id>]    snow servers recent
                       snow servers <game> --player <name>
                """);
            return 2;
        }
        if (CliSupport.ValueAfter(args, "--player") is { } player) return await FindPlayerAsync(first, player, cts.Token);
        return await ListAsync(first, words, args, cts.Token);
    }

    private async Task<int> ShowOrJoinAsync(bool join, List<string> words, string[] args, CancellationToken cancellationToken)
    {
        var server = await FindServerAsync(serverBrowser, words.Skip(1).ToList(), cancellationToken);
        if (server is null) return 1;
        if (!join) { PrintServerDetails(await serverBrowser.GetDetailsAsync(server, ServerBookmarks.LastList(), ConsoleReporter.Instance, cancellationToken)); return 0; }
        if (ServerBrowser.IsGatewayGame(server.Game))
        {
            Console.Error.WriteLine(ServerBrowser.CantJoinYet(server.Game));
            return 1;
        }
        if (server.Guid is not { } guid)
        {
            Console.Error.WriteLine($"Snow can't join {server.DisplayName}: neither bflist.io nor Battlelog gave its server id.");
            return 1;
        }
        var password = CliSupport.ValueAfter(args, "--password") ?? CliSupport.ValueAfter(args, "--pw");
        if (server.Password && password is null)
        {
            Console.Error.WriteLine($"{server.DisplayName} needs a password: snow servers join {words[1]} --password <p>");
            return 1;
        }
        var spectate = args.Contains("--spectate");
        Console.WriteLine($"Joining {server.DisplayName} ({server.Game.ToUpperInvariant()}, {server.Players}/{server.MaxPlayers})");
        ServerBookmarks.AddRecent(server.Game, server.Id, server.DisplayName);
        if (server.Game != "vu")
            return await launch.JoinAsync(server.Game, guid, password, spectate ? "spectator" : "soldier");
        if (await HostControl.TryRunAsync(new HostCommand("join-vu", Server: guid, Password: password, Spectate: spectate),
                ConsoleReporter.Instance, cancellationToken) is { } hosted) return hosted;
        return await launchFactory.Create().JoinVuAsync(guid, password, spectate, ConsoleReporter.Instance, cancellationToken) ? 0 : 1;
    }

    private async Task<int> FavoritesAsync(List<string> words, CancellationToken cancellationToken)
    {
        var action = words.Count > 1 ? words[1].ToLowerInvariant() : "list";
        if (action is "add" or "remove" && words.Count > 2)
        {
            var server = await FindServerAsync(serverBrowser, words.Skip(2).ToList(), cancellationToken);
            if (server is null) return 1;
            var changed = action == "add"
                ? ServerBookmarks.AddFavorite(server.Game, server.Id, server.DisplayName)
                : ServerBookmarks.RemoveFavorite(server.Game, server.Id);
            Console.WriteLine(action == "add"
                ? (changed ? $"Added {server.DisplayName} to your favourites." : $"{server.DisplayName} is already a favourite.")
                : (changed ? $"Removed {server.DisplayName} from your favourites." : $"{server.DisplayName} wasn't a favourite."));
            return 0;
        }
        if (action != "list") { Console.Error.WriteLine("Usage: snow servers fav [list | add <number|id> | remove <number|id>]"); return 2; }
        return await ShowBookmarksAsync(serverBrowser, "favourites", ServerBookmarks.Favorites, cancellationToken);
    }

    private static async Task<int> FindPlayerAsync(string game, string player, CancellationToken cancellationToken)
    {
        var bflist = new Snow.Content.Servers.BflistClient();
        Snow.Content.Servers.BflistServer? on;
        try { on = await bflist.FindPlayerServerAsync(FriendLocator.ToBfGame(game), player, cancellationToken); }
        catch (HttpRequestException ex) { Console.Error.WriteLine($"bflist.io: {ex.Message}"); return 1; }
        if (on is null) { Console.WriteLine($"bflist doesn't see {player} on a {game} server right now."); return 1; }
        var found = ServerBrowser.Merge(game, new[] { on })[0];
        ServerBookmarks.RememberList(new[] { found });
        PrintServerRow(1, found);
        return 0;
    }

    private async Task<int> ListAsync(string game, List<string> words, string[] args, CancellationToken cancellationToken)
    {
        var filter = new ServerFilter
        {
            Text = words.Count > 1 ? string.Join(' ', words.Skip(1)) : null,
            Mode = CliSupport.ValueAfter(args, "--mode"),
            Map = CliSupport.ValueAfter(args, "--map"),
            Region = CliSupport.ValueAfter(args, "--region"),
            MinFree = int.TryParse(CliSupport.ValueAfter(args, "--free"), out var free) ? free : 0,
            IncludeEmpty = args.Contains("--empty"),
            NoPassword = args.Contains("--no-password"),
            Ranked = args.Contains("--ranked") ? true : null,
            PunkBuster = args.Contains("--pb") ? true : null,
            FriendsOnly = args.Contains("--friends-only"),
        };
        var sort = Enum.TryParse<ServerSort>(CliSupport.ValueAfter(args, "--sort") ?? "players", ignoreCase: true, out var parsedSort) ? parsedSort : ServerSort.Players;

        Console.Error.Write($"Fetching {game.ToUpperInvariant()} servers ({game switch { "bf1" or "bfv" => "EA's Battlefield service", "vu" => "bflist.io", _ => "bflist.io + EA's game server" }})...");
        var result = await serverBrowser.ListAsync(game, cancellationToken);
        var servers = result.Servers;
        if (args.Contains("--friends") || args.Contains("--friends-only"))
        {
            Console.Error.Write(" friends...");
            servers = await serverBrowser.AddFriendsAsync(servers, ConsoleReporter.Instance, cancellationToken);
        }
        Console.Error.WriteLine();
        foreach (var problem in result.Problems) Console.Error.WriteLine($"  ({problem})");

        var matching = ServerBrowser.Apply(servers, filter).ToList();
        var limit = args.Contains("--all") ? int.MaxValue : 40;
        var toPing = sort == ServerSort.Ping ? matching : ServerBrowser.Sort(matching, sort).Take(limit).ToList();
        var pinged = (await ServerBrowser.PingAsync(toPing, cancellationToken)).ToDictionary(s => s.Id);
        matching = matching.Select(s => pinged.GetValueOrDefault(s.Id) ?? s).ToList();
        var shown = ServerBrowser.Sort(matching, sort).Take(limit).ToList();

        var total = servers.Count;
        var empty = filter.IncludeEmpty ? "" : $", {servers.Count(s => s.Players == 0)} empty hidden (--empty)";
        Console.WriteLine($"{matching.Count} of {total} {game.ToUpperInvariant()} servers{empty}:");
        for (var i = 0; i < shown.Count; i++) PrintServerRow(i + 1, shown[i]);
        if (matching.Count > shown.Count) Console.WriteLine($"  ... and {matching.Count - shown.Count} more (narrow it down, or --all)");
        if (shown.Count > 0) Console.WriteLine("Join one: snow servers join <number>   Details: snow servers show <number>");
        ServerBookmarks.RememberList(shown);
        return 0;
    }

    private static async Task<GameServer?> FindServerAsync(ServerBrowser browser, List<string> words, CancellationToken cancellationToken)
    {
        if (words.Count == 0) { Console.Error.WriteLine("Which server? A number from the last `snow servers` list, or a server id."); return null; }
        if (words.Count == 1 && int.TryParse(words[0], out var number))
        {
            if (ServerBookmarks.FromLastList(number) is { } listed) return listed;
            Console.Error.WriteLine($"There's no server {number} in the last list. List them first: snow servers <bf3|bf4|bfh|bf1|bfv|vu>");
            return null;
        }
        var game = words.Count > 1 && ServerBrowser.Games.Contains(words[0].ToLowerInvariant()) ? words[0].ToLowerInvariant() : null;
        var id = words[^1];
        if (ServerBookmarks.LastList().FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase) && (game is null || s.Game == game)) is { } known)
            return known;
        var bookmarked = ServerBookmarks.Favorites.Concat(ServerBookmarks.Recent)
            .FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase) && (game is null || r.Game == game));
        game ??= bookmarked?.Game;
        if (game is null) { Console.Error.WriteLine($"Which game is {id} on? snow servers show <bf3|bf4|bfh|bf1|bfv|vu> {id}"); return null; }
        var all = await browser.ListAsync(game, cancellationToken);
        return all.Servers.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))
               ?? new GameServer(game, id, bookmarked?.Name ?? id, "", 0, 0, 0, 0, null, null, null, false, null, null, null, null,
                   ServerSource.None, Array.Empty<Snow.Content.Servers.BflistPlayer>()) { IdKind = ServerBrowser.KindOf(id) };
    }

    private static async Task<int> ShowBookmarksAsync(ServerBrowser browser, string what, IReadOnlyList<ServerRef> refs, CancellationToken cancellationToken)
    {
        if (refs.Count == 0)
        {
            Console.WriteLine(what == "favourites" ? "No favourites yet: snow servers fav add <number>" : "No servers played through Snow yet.");
            return 0;
        }
        var live = new Dictionary<string, GameServer>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in refs.Select(r => r.Game).Distinct())
            foreach (var s in (await browser.ListAsync(game, cancellationToken)).Servers) live.TryAdd(s.Id, s);
        var shown = refs.Select(r => live.GetValueOrDefault(r.Id) ?? new GameServer(r.Game, r.Id, r.Name ?? r.Id, "", 0, 0, 0, 0,
            null, null, null, false, null, null, null, null, ServerSource.None, Array.Empty<Snow.Content.Servers.BflistPlayer>()) { IdKind = ServerBrowser.KindOf(r.Id) }).ToList();
        Console.WriteLine($"Your {what}:");
        for (var i = 0; i < shown.Count; i++)
        {
            PrintServerRow(i + 1, shown[i], withGame: true);
            if (shown[i].Sources == ServerSource.None) Console.WriteLine("          (not listed right now)");
        }
        ServerBookmarks.RememberList(shown);
        return 0;
    }

    private static void PrintServerRow(int number, GameServer s, bool withGame = false)
    {
        static string Fit(string? t, int n) { t = (t ?? "").Trim(); return t.Length <= n ? t.PadRight(n) : t[..(n - 1)] + "…"; }
        var players = s.MaxPlayers > 0 ? $"{s.Players,3}/{s.MaxPlayers,-3}" : "       ";
        var queue = s.Queue > 0 ? $"+{s.Queue,-2}" : "   ";
        var ping = s.Ping is { } ms ? $"{ms,4}ms" : "      ";
        var game = withGame ? $"{s.Game.ToUpperInvariant(),-4}" : "";
        var friends = s.Friends.Count > 0 ? $"  ★ {string.Join(", ", s.Friends)}" : "";
        Console.WriteLine($"{number,3} {game}{players}{queue}{(s.Password ? "🔒" : "  ")} {Fit(s.DisplayName, 42)} {Fit(s.MapLabel ?? s.Map, 20)} {Fit(s.ModeLabel, 16)} {Fit(s.Country ?? s.Region, 3)}{ping}{friends}");
    }

    private static void PrintServerDetails(ServerDetails d)
    {
        var s = d.Server;
        Console.WriteLine(s.DisplayName);
        Console.WriteLine($"  {s.Game.ToUpperInvariant()} · {s.MapLabel ?? s.Map ?? "?"} · {s.ModeLabel ?? "?"} · {s.Players}/{s.MaxPlayers}" +
                          (s.Queue > 0 ? $" (+{s.Queue} queued)" : "") + (s.Reserved is { } reserved ? $" · {reserved} slots reserved" : "") + (s.Password ? " · password" : "") +
                          (s.Ranked == true ? " · ranked" : "") + (s.PunkBuster == true ? " · PunkBuster" : ""));
        if (s.Ip.Length > 0) Console.WriteLine($"  {s.Address} · {s.Region ?? "?"}{(s.Country is null ? "" : " / " + s.Country)} · {s.Id}");
        else if (s.Sources.HasFlag(ServerSource.Blaze)) Console.WriteLine($"  Address not public · {s.Region ?? "?"}{(s.Country is null ? "" : " / " + s.Country)} · {s.Id}");
        if (d.Message is { } message) Console.WriteLine($"  \"{message}\"");
        if (d.Description is { } description)
            foreach (var line in description.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(6))
                Console.WriteLine($"  {line}");
        if (d.Rotation.Count > 0)
            Console.WriteLine($"  Rotation: {string.Join(" → ", d.Rotation.Take(12).Select(r => r.Mode is null ? r.Map : $"{r.Map} ({r.Mode})"))}{(d.Rotation.Count > 12 ? " …" : "")}");
        if (d.PlayersProblem is { } problem) Console.WriteLine($"  {problem}");
        if (d.Players.Count == 0) { if (d.PlayersProblem is null) Console.WriteLine("  No players listed."); return; }
        foreach (var team in d.Players.GroupBy(p => p.Team > 0 ? $"Team {p.Team}" : p.State == PlayerState.TeamUnknown ? "Players" : ServerPlayer.Label(p.State))
                     .OrderBy(g => g.First().Team <= 0).ThenBy(g => g.First().Team).ThenBy(g => g.First().State))
        {
            Console.WriteLine($"  {team.Key} ({team.Count()}):");
            foreach (var p in team.OrderByDescending(p => p.Score).ThenByDescending(p => p.Rank))
                Console.WriteLine(s.Game == "bf1"
                    ? $"    {p.Name,-22} {(p.ClanTag is { Length: > 0 } tag ? $"[{tag}]" : ""),-8} rank {p.Rank,-4} {(p.Ping is { } bf1Ms ? $"{bf1Ms}ms" : "")}"
                    : p.Team <= 0 && p.Score == 0
                    ? $"    {p.Name}"
                    : $"    {p.Name,-22} {p.Squad ?? "",-8} {p.Score,6}  {p.Kills,3}/{p.Deaths,-3} {(p.Ping is { } ms ? $"{ms}ms" : "")}");
        }
    }
}
