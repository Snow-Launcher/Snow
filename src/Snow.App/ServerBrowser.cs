using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;
using Snow.Content.Servers;
using Snow.Core.Battlelog;
using Snow.Core.Platform;

namespace Snow.App;

public sealed partial class ServerBrowser : IDisposable
{
    public static IReadOnlyList<int?> WholeTickets(IReadOnlyList<BflistTeam>? teams) =>
        teams is null ? Array.Empty<int?>() : teams.Select(t => t.Tickets is { } v && v >= 0 ? (int?)(int)Math.Floor(v) : null).ToList();

    private readonly SnowSession _session;

    private readonly FriendsHub _friends;
    private readonly FriendLocator _locator;

    public ServerBrowser(SnowSession session, FriendsHub friends, FriendLocator locator)
    {
        _session = session;
        _friends = friends;
        _locator = locator;
    }

    public static readonly string[] Games = { "bf3", "bf4", "bfh", "bf1", "bfv", "vu" };

    public static bool HasBattlelogPage(string game) => game is "bf3" or "bf4" or "bfh";

    private readonly object _gatewayLock = new();
    private readonly Dictionary<string, SpartaGateway> _gateways = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (BlazeRoster Roster, string Account)> _rosters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _rosterNotOwned = new(StringComparer.Ordinal);
    private string? _gatewayAccount;
    private readonly Dictionary<string, BlazeServerList> _blazeLists = new(StringComparer.Ordinal);
    private string? _blazeListsAccount;

    public void Dispose()
    {
        lock (_gatewayLock)
        {
            foreach (var list in _blazeLists.Values) list.Dispose();
            _blazeLists.Clear();
            _blazeListsAccount = null;
            foreach (var (roster, _) in _rosters.Values) roster.Dispose();
            _rosters.Clear();
            _gateways.Clear();
        }
    }

    public async Task<ServerListResult> ListAsync(string game, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        if (IsGatewayGame(game)) return new ServerListResult(await GatewayListAsync(game, problems, cancellationToken).ConfigureAwait(false), problems);
        var bflistTask = BflistAsync(game, problems, cancellationToken);
        var blazeTask = HasBlazeList(game) ? BlazeListAsync(game, problems, cancellationToken)
            : Task.FromResult<IReadOnlyList<BlazeServer>>(Array.Empty<BlazeServer>());
        await Task.WhenAll(bflistTask, blazeTask).ConfigureAwait(false);
        return new ServerListResult(Merge(game, bflistTask.Result, blazeTask.Result), problems);
    }

    public static bool HasBlazeList(string game) => game is "bf3" or "bf4" or "bfh";

    private static bool IsGameRunning(string game) =>
        GameProcesses.IsRunning(game) || (game is "bf4" or "bfh" && GameProcesses.IsRunning(game + "_x86"));

    private BlazeServerList? BlazeListClient(string game)
    {
        var account = _session.Store.GetActiveId();
        if (account is null) return null;
        lock (_gatewayLock)
        {
            if (_blazeListsAccount != account)
            {
                foreach (var list in _blazeLists.Values) list.Dispose();
                _blazeLists.Clear();
                _blazeListsAccount = account;
            }
            if (_blazeLists.TryGetValue(game, out var known)) return known;
            bool Running() => IsGameRunning(game);
            BlazeServerList? created = game switch
            {
                "bf3" => BlazeServerList.Bf3(Bf3SignInAsync, Running),
                "bf4" => BlazeServerList.Bf4(token => _session.GetAuthCodeForAsync(account, BlazeServerList.Bf4ClientId, token), Running),
                "bfh" => BlazeServerList.Bfh(token => _session.GetAuthCodeForAsync(account, BlazeServerList.BfhClientId, token), Running),
                _ => null,
            };
            if (created is not null) _blazeLists[game] = created;
            return created;
        }
    }

    private async Task<Bf3SignIn?> Bf3SignInAsync(CancellationToken cancellationToken) =>
        await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is { } battlelog
        && long.TryParse(battlelog.PersonaId, NumberStyles.None, CultureInfo.InvariantCulture, out var persona)
        && await battlelog.LoginTokenAsync("bf3", cancellationToken).ConfigureAwait(false) is { } token
            ? new Bf3SignIn(token, persona) : null;

    private async Task<IReadOnlyList<BlazeServer>> BlazeListAsync(string game, List<string>? problems, CancellationToken cancellationToken)
    {
        var title = GameName(game);
        if (BlazeListClient(game) is not { } blaze)
        {
            if (problems is not null) lock (problems) problems.Add($"Not signed in: private servers and {title}'s own player counts are left out (snow login)");
            return Array.Empty<BlazeServer>();
        }
        try
        {
            if (game == "bf3" && await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                if (problems is not null) lock (problems) problems.Add($"Not signed in: private servers and {title}'s own player counts are left out (snow login)");
                return Array.Empty<BlazeServer>();
            }
            return await blaze.ListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is BlazeException or HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            if (problems is not null) lock (problems) problems.Add($"{title}'s game server list didn't answer ({ex.Message})");
            return Array.Empty<BlazeServer>();
        }
    }

    internal async Task<JoinTarget?> FindJoinTargetAsync(string game, string guid, CancellationToken cancellationToken) =>
        HasBlazeList(game) ? JoinTargetIn(await BlazeListAsync(game, null, cancellationToken).ConfigureAwait(false), guid) : null;

    internal static JoinTarget? JoinTargetIn(IReadOnlyList<BlazeServer> servers, string guid) =>
        servers.FirstOrDefault(b => string.Equals(b.Guid, guid, StringComparison.OrdinalIgnoreCase)) is { } found
            ? new JoinTarget(found.GameId.ToString(CultureInfo.InvariantCulture), found.Name, found.Password) : null;

    private static async Task<IReadOnlyList<BflistServer>> BflistAsync(string game, List<string> problems, CancellationToken cancellationToken)
    {
        try
        {
            var bflist = new BflistClient();
            return await bflist.ListServersAsync(FriendLocator.ToBfGame(game), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            lock (problems) problems.Add($"bflist.io didn't answer ({ex.Message})");
            return Array.Empty<BflistServer>();
        }
    }

    public static bool IsGatewayGame(string game) => game is "bf1" or "bfv";

    public static string? JoinId(GameServer server) => server.Game == "bfv" ? null : IsGatewayGame(server.Game) ? server.GameId : server.Guid;

    public static string CantJoin(GameServer server) => server.Game switch
    {
        "bfv" => "Battlefield V ignores a server it's started for, so join from inside Battlefield V.",
        _ when IsGatewayGame(server.Game) => "EA's server list gave no game id for it.",
        _ => "neither bflist.io nor Battlelog gave its server id.",
    };

    public static bool CanJoin(GameServer server) => JoinId(server) is not null;

    public static ServerIdKind KindOf(string id) =>
        id.Contains(':') ? ServerIdKind.Address : id.Length > 0 && id.All(char.IsAsciiDigit) ? ServerIdKind.GameId : ServerIdKind.Guid;

    private static string GameName(string game) => game switch
    {
        "bf3" => "Battlefield 3",
        "bf4" => "Battlefield 4",
        "bfh" => "Battlefield Hardline",
        "bfv" => "Battlefield V",
        _ => "Battlefield 1",
    };

    public static IReadOnlyList<GameServer> Merge(string game, IReadOnlyList<BflistServer> bflist, IReadOnlyList<BlazeServer>? blaze = null)
    {
        var inBlaze = (blaze ?? []).GroupBy(b => b.Guid, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var result = new List<GameServer>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bflist)
        {
            var key = b.Guid.Length > 0 ? b.Guid : $"{b.Ip}:{b.Port}";
            if (!seen.Add(key)) continue;
            result.Add(new GameServer(game, key, b.Name, b.Ip, b.Port, b.NumPlayers, b.MaxPlayers, 0,
                b.Map, b.MapLabel ?? Snow.Core.Game.MapNames.Of(game, b.Map), b.GameType, b.Password, b.Ranked, b.PunkBuster,
                b.Region, b.Country, ServerSource.Bflist, b.Players)
                { IdKind = b.Guid.Length > 0 ? ServerIdKind.Guid : ServerIdKind.Address, Tickets = WholeTickets(b.Teams) }
                .WithBlaze(inBlaze.GetValueOrDefault(key), countPlayers: false));
        }
        foreach (var b in blaze ?? [])
        {
            if (!seen.Add(b.Guid)) continue;
            result.Add(new GameServer(game, b.Guid, b.Name, "", 0, 0, b.MaxPlayers, 0, b.Map, Snow.Core.Game.MapNames.Of(game, b.Map), b.Mode, b.Password, null,
                b.PunkBuster, b.Region, b.Country, ServerSource.None, Array.Empty<BflistPlayer>())
                .WithBlaze(b, countPlayers: true));
        }
        return result;
    }

    public static IEnumerable<GameServer> Apply(IEnumerable<GameServer> servers, ServerFilter filter) => servers.Where(s =>
        (filter.IncludeEmpty || s.Players > 0 || s.Friends.Count > 0) &&
        (filter.Text is not { Length: > 0 } text || Has(s.Name, text) || Has(s.MapLabel, text) || Has(s.Map, text) || Has(s.ModeLabel, text)) &&
        (filter.Mode is not { Length: > 0 } mode || Has(s.Mode, mode) || Has(s.ModeLabel, mode)) &&
        (filter.Map is not { Length: > 0 } map || Has(s.MapLabel, map) || Has(s.Map, map)) &&
        (filter.Region is not { Length: > 0 } region || string.Equals(s.Region, region, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(s.Country, region, StringComparison.OrdinalIgnoreCase)) &&
        s.Free >= filter.MinFree &&
        (!filter.NoPassword || !s.Password) &&
        (filter.Ranked is not { } ranked || s.Ranked == ranked) &&
        (filter.PunkBuster is not { } pb || s.PunkBuster == pb) &&
        (!filter.FriendsOnly || s.Friends.Count > 0));

    public static IEnumerable<GameServer> Sort(IEnumerable<GameServer> servers, ServerSort sort) => Sort(servers, s => s, sort);

    public static IEnumerable<T> Sort<T>(IEnumerable<T> items, Func<T, GameServer> server, ServerSort sort)
    {
        var friendsFirst = items.OrderByDescending(i => server(i).Friends.Count > 0);
        return sort switch
        {
            ServerSort.Name => friendsFirst.ThenBy(i => server(i).Name.Trim(), StringComparer.OrdinalIgnoreCase),
            ServerSort.Map => friendsFirst.ThenBy(i => server(i).MapLabel ?? server(i).Map ?? "~", StringComparer.OrdinalIgnoreCase).ThenByDescending(i => server(i).Players),
            ServerSort.Ping => friendsFirst.ThenBy(i => server(i).Ping ?? int.MaxValue).ThenByDescending(i => server(i).Players),
            _ => friendsFirst.ThenByDescending(i => server(i).Players).ThenByDescending(i => server(i).Queue).ThenBy(i => server(i).Name, StringComparer.OrdinalIgnoreCase),
        };
    }

    public static async Task<IReadOnlyList<GameServer>> PingAsync(IReadOnlyList<GameServer> servers, CancellationToken cancellationToken = default)
    {
        using var gate = new SemaphoreSlim(24);
        var tasks = servers.Select(async s =>
        {
            if (s.Ip.Length == 0) return s;
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(s.Ip, TimeSpan.FromMilliseconds(1000), cancellationToken: cancellationToken).ConfigureAwait(false);
                return reply.Status == IPStatus.Success ? s with { Ping = (int)reply.RoundtripTime } : s;
            }
            catch (Exception ex) when (ex is PingException or ArgumentException or InvalidOperationException) { return s; }
            finally { gate.Release(); }
        });
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async Task<BattlelogPresence.PlayingServer?> FindPlayerAsync(string game, string playerName, CancellationToken cancellationToken = default)
    {
        if (!HasBattlelogPage(game)) return null;
        try
        {
            if (await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is not { } battlelog) return null;
            return await BattlelogPresence.PlayingServerAsync(battlelog, game, playerName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException ||
                                   (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public async Task<bool> WaitOnServerAsync(string game, string serverGuid, DateTimeOffset since, TimeSpan limit, CancellationToken cancellationToken = default)
    {
        if (!HasBattlelogPage(game)) return false;
        try
        {
            if (await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is not { PersonaName: { Length: > 0 } me } battlelog) return false;
            var until = DateTime.UtcNow + limit;
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
                var on = await BattlelogPresence.PlayingServerAsync(battlelog, game, me, cancellationToken).ConfigureAwait(false);
                if (on is not null && string.Equals(on.Guid, serverGuid, StringComparison.OrdinalIgnoreCase) && (on.UpdatedAt is null || on.UpdatedAt >= since))
                    return true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException ||
                                   (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)) { }
        return false;
    }

    public async Task<IReadOnlyList<ServerPlayer>> GetBattlelogPlayersAsync(string game, string serverGuid, CancellationToken cancellationToken = default)
    {
        if (!HasBattlelogPage(game) || await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is not { } battlelog) return [];
        return ReadPlayers(await battlelog.GetXhrAsync($"/{game}/servers/getPlayersOnServer/pc/{serverGuid}/", cancellationToken).ConfigureAwait(false));
    }

    public async Task<string?> PlayerGravatarAsync(string game, string playerName, CancellationToken cancellationToken = default)
    {
        if (!HasBattlelogPage(game)) return null;
        try
        {
            if (await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is not { } battlelog) return null;
            return BattlelogPresence.GravatarOf(await battlelog.GetAjaxAsync($"/{game}/user/{Uri.EscapeDataString(playerName)}/", cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException ||
                                   (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public static string? ProfileUrl(string game, string playerName) => HasBattlelogPage(game)
        ? $"https://battlelog.battlefield.com/{game}/user/{Uri.EscapeDataString(playerName)}/"
        : null;

    public async Task<IReadOnlyList<GameServer>> AddFriendsAsync(IReadOnlyList<GameServer> servers, IReporter? reporter,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<FriendLocation> located;
        try
        {
            await using var presence = await _friends.OpenPresenceAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            try { await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
            var playing = presence.Statuses.Where(s => s.Online && s.Presence?.InGame == true).ToList();
            located = playing.Count == 0 ? Array.Empty<FriendLocation>()
                : await _locator.LocateAsync(playing, reporter, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Fallback.Report(reporter, "Finding friends on the servers", ex);
            return servers;
        }

        var byServer = located.GroupBy(l => l.Server, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(l => l.Friend.DisplayName).ToList(), StringComparer.OrdinalIgnoreCase);
        return servers.Select(s => byServer.TryGetValue(s.Id, out var names) ? s with { Friends = names } : s).ToList();
    }

    public async Task<ServerDetails> GetDetailsAsync(GameServer server, IReadOnlyList<GameServer>? known, IReporter? reporter,
        CancellationToken cancellationToken = default)
    {
        if (IsGatewayGame(server.Game)) return await GatewayDetailsAsync(server, reporter, cancellationToken).ConfigureAwait(false);
        string? description = null, message = null;
        ServerRules? rules = null;
        int currentIndex = -1, nextIndex = -1;
        var rotation = new List<(string, string?)>();
        var players = new List<ServerPlayer>();

        if (server.Ip.Length > 0)
        {
            try
            {
                var bflist = new BflistClient();
                if (await bflist.GetServerAsync(FriendLocator.ToBfGame(server.Game), server.Ip, server.Port, cancellationToken).ConfigureAwait(false) is { } live)
                {
                    server = server with { Players = live.NumPlayers, MaxPlayers = live.MaxPlayers, Map = live.Map ?? server.Map, MapLabel = live.MapLabel ?? server.MapLabel, Mode = live.GameType ?? server.Mode,
                        Tickets = WholeTickets(live.Teams) };
                    players.AddRange(live.Players.Select(p => new ServerPlayer(p.Name, p.Team, p.SquadLabel, p.Score, p.Kills, p.Deaths,
                        p.Ping is > 0 and < 9999 ? p.Ping : null, p.Rank, p.Type)));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)) { }
        }

        if (server.Game != "vu" && server.Guid is { } guid)
        {
            try
            {
                if (await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is { } battlelog)
                {
                    var page = await battlelog.GetAjaxAsync($"/{server.Game}/servers/show/pc/{guid}/", cancellationToken).ConfigureAwait(false);
                    (description, message) = ReadShowPage(page, rotation);
                    rules = ReadRules(page);
                    (currentIndex, nextIndex) = ReadRotationPosition(page);
                    if (players.Count == 0)
                    {
                        var liveQuery = server.Game switch
                        {
                            "bf3" when ReadGameId(page) is { } gameId => QueryBf3Async(server, gameId, cancellationToken),
                            "bf4" or "bfh" => new KeeperClient().SnapshotAsync(guid, cancellationToken),
                            _ => Task.FromResult<System.Text.Json.Nodes.JsonObject?>(null),
                        };
                        var names = await battlelog.GetXhrAsync($"/{server.Game}/servers/getPlayersOnServer/pc/{guid}/", cancellationToken).ConfigureAwait(false);
                        if (await liveQuery.ConfigureAwait(false) is { } live)
                        {
                            var (livePlayers, tickets, maxPlayers) = ReadLive(live);
                            server = server with { Players = livePlayers.Count, MaxPlayers = maxPlayers > 0 ? maxPlayers : server.MaxPlayers, Tickets = tickets };
                            players.AddRange(livePlayers);
                        }
                        else players.AddRange(ReadPlayers(names));
                    }
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Reading the server's Battlelog page", ex); }
        }

        if (HasBlazeList(server.Game) && server.Guid is { } blazeGuid &&
            (await BlazeListAsync(server.Game, null, cancellationToken).ConfigureAwait(false)).FirstOrDefault(b => string.Equals(b.Guid, blazeGuid, StringComparison.OrdinalIgnoreCase)) is { } blaze)
        {
            var withStates = WithBlazeStates(players, blaze.Players);
            players.Clear();
            players.AddRange(withStates);
            server = server.WithBlaze(blaze, countPlayers: !server.Sources.HasFlag(ServerSource.Bflist) && players.All(p => p.Team == 0));
        }

        var mapLabels = (known ?? Array.Empty<GameServer>()).Append(server)
            .Where(s => s.Map is not null && s.MapLabel is not null).GroupBy(s => s.Map!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().MapLabel!, StringComparer.OrdinalIgnoreCase);
        var labels = rotation.Select(r => (Map: mapLabels.GetValueOrDefault(r.Item1) ?? Snow.Core.Game.MapNames.Of(server.Game, r.Item1) ?? r.Item1,
            Mode: server.Game == "bf4" ? Label(BattlelogModes.Bf4ModeName(r.Item2) ?? r.Item2)
                : BattlelogModes.ModeLabel(r.Item2) ?? Label(r.Item2))).ToList();
        if (currentIndex < 0 || currentIndex >= rotation.Count)
            currentIndex = rotation.FindIndex(r => string.Equals(r.Item1, server.Map, StringComparison.OrdinalIgnoreCase));
        if (nextIndex < 0 || nextIndex >= rotation.Count)
            nextIndex = currentIndex >= 0 && rotation.Count > 1 ? (currentIndex + 1) % rotation.Count : -1;
        var entries = rotation.Select((r, i) => new RotationEntry(r.Item1, labels[i].Map, labels[i].Mode, i == currentIndex, i == nextIndex && i != currentIndex)).ToList();
        return new ServerDetails(server, description, message, labels, players) { Rules = rules, RotationEntries = entries };
    }

    private static async Task<System.Text.Json.Nodes.JsonObject?> QueryBf3Async(GameServer server, ulong gameId, CancellationToken cancellationToken)
    {
        if (!System.Net.IPAddress.TryParse(server.Ip, out var address) || server.Port is <= 0 or > 65535) return null;
        try { return await Bf3ServerQuery.QueryAsync(new System.Net.IPEndPoint(address, server.Port), gameId, cancellationToken).ConfigureAwait(false); }
        catch (FormatException) { return null; }
    }

    public static string RegionLabel(string region) => region switch
    {
        "NAm" => "NA",
        "SAm" => "SA",
        "Afr" => "AF",
        _ => region,
    };

    public static string? Label(string? mode) =>
        mode is null ? null : CamelSplit().Replace(mode.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'), " $1");

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex CamelSplit();
}
