using Snow.App;

namespace Snow.Gui.Services;

public sealed class ServerListCache(ServerBrowser browser, GuiReporter reporter)
{
    private readonly Dictionary<string, Task<ServerListResult>> _lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _fetched = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Task<IReadOnlyDictionary<string, ServerPlayer>> List, DateTime At)> _rosters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<ServerListResult>> _pinged = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly Dictionary<string, int?> _pingByIp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<ServerDetails>> _details = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _detailsAt = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan LiveDetailsFor = TimeSpan.FromSeconds(30);

    public IReadOnlyCollection<string> FriendNames { get; set; } = Array.Empty<string>();

    public HashSet<string> PendingNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<ServerListResult> GetAsync(string game, bool refresh = false)
    {
        lock (_gate)
        {
            if (!refresh && _lists.TryGetValue(game, out var kept) && !kept.IsFaulted && !kept.IsCanceled) return kept;
            var fresh = Task.Run(() => FetchAsync(game));
            _lists[game] = fresh;
            _fetched[game] = DateTime.UtcNow;
            _pinged.Remove(game);
            foreach (var key in _details.Keys.Where(k => k.StartsWith(game + "/", StringComparison.OrdinalIgnoreCase)).ToList()) _details.Remove(key);
            return fresh;
        }
    }

    public async Task<GameServer?> FindAsync(string game, string guid, TimeSpan maxAge)
    {
        bool stale;
        lock (_gate) stale = !_fetched.TryGetValue(game, out var at) || DateTime.UtcNow - at > maxAge;
        try
        {
            var list = await GetAsync(game, refresh: stale).ConfigureAwait(false);
            return list.Servers.FirstOrDefault(s => string.Equals(s.Guid, guid, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException) { return null; }
    }

    public GameServer? TryFind(string game, string guid)
    {
        Task<ServerListResult>? list;
        lock (_gate) _lists.TryGetValue(game, out list);
        return list is { IsCompletedSuccessfully: true }
            ? list.Result.Servers.FirstOrDefault(s => string.Equals(s.Guid, guid, StringComparison.OrdinalIgnoreCase))
            : null;
    }

    public bool IsFresh(string game, TimeSpan maxAge)
    {
        lock (_gate) return _fetched.TryGetValue(game, out var at) && DateTime.UtcNow - at <= maxAge;
    }

    public static string Describe(GameServer server) =>
        string.Join(" · ", new[] { server.ModeLabel, server.MapLabel ?? server.Map, $"{server.Players}/{server.MaxPlayers}" }.Where(x => !string.IsNullOrWhiteSpace(x)));

    private readonly Dictionary<string, ServerListResult> _lastGood = new(StringComparer.OrdinalIgnoreCase);

    private static string KeptFile(string game) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "servers", game + ".json");

    private static readonly System.Text.Json.JsonSerializerOptions KeptJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    private async Task<ServerListResult> FetchAsync(string game)
    {
        var result = await browser.ListAsync(game, withBattlelog: true).ConfigureAwait(false);
        if (result.Servers.Count > 0)
        {
            lock (_gate) _lastGood[game] = result with { KeptFrom = DateTime.Now };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(KeptFile(game))!);
                await File.WriteAllTextAsync(KeptFile(game), System.Text.Json.JsonSerializer.Serialize(new KeptList(DateTime.Now, result.Servers), KeptJson)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
            return result;
        }
        ServerListResult? before;
        lock (_gate) _lastGood.TryGetValue(game, out before);
        if (before is null)
        {
            try
            {
                if (File.Exists(KeptFile(game)) &&
                    System.Text.Json.JsonSerializer.Deserialize<KeptList>(await File.ReadAllTextAsync(KeptFile(game)).ConfigureAwait(false), KeptJson) is { Servers.Count: > 0 } kept)
                    before = new ServerListResult(kept.Servers, Array.Empty<string>()) { KeptFrom = kept.At };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException) { }
        }
        return before is null ? result : before with { Problems = result.Problems };
    }

    private sealed record KeptList(DateTime At, IReadOnlyList<GameServer> Servers);

    public Task<ServerListResult> GetPingedAsync(string game)
    {
        lock (_gate)
        {
            if (_pinged.TryGetValue(game, out var kept) && !kept.IsFaulted) return kept;
            var list = GetAsync(game);
            var pinged = Task.Run(async () =>
            {
                var result = await list.ConfigureAwait(false);
                List<GameServer> toMeasure;
                lock (_gate) toMeasure = result.Servers.Where(s => s.Ip.Length > 0 && !_pingByIp.ContainsKey(s.Ip)).DistinctBy(s => s.Ip).ToList();
                var measured = await ServerBrowser.PingAsync(toMeasure).ConfigureAwait(false);
                lock (_gate)
                {
                    foreach (var s in measured) _pingByIp[s.Ip] = s.Ping;
                    return new ServerListResult(result.Servers.Select(s => s with { Ping = _pingByIp.GetValueOrDefault(s.Ip) }).ToList(), result.Problems);
                }
            });
            _pinged[game] = pinged;
            return pinged;
        }
    }

    public IReadOnlyList<string> FriendsOn(GameServer server)
    {
        if (FriendNames.Count == 0 || server.PlayerList.Count == 0) return Array.Empty<string>();
        var friends = FriendNames as ISet<string> ?? new HashSet<string>(FriendNames, StringComparer.OrdinalIgnoreCase);
        return server.PlayerList.Where(p => friends.Contains(p.Name)).Select(p => p.Name).ToList();
    }

    public static bool HasPlayersInList(GameServer server) => server.Sources.HasFlag(ServerSource.Bflist);

    public Task<ServerDetails> GetBattlelogDetailsAsync(GameServer server, IReadOnlyList<GameServer> known)
    {
        var key = $"{server.Game}/{server.Guid}";
        lock (_gate)
        {
            if (_details.TryGetValue(key, out var kept) && !kept.IsFaulted && Keep(server, kept, _detailsAt.GetValueOrDefault(key))) return kept;
            var task = Task.Run(() => browser.GetDetailsAsync(server, known, reporter.Background));
            _details[key] = task;
            _detailsAt[key] = DateTime.UtcNow;
            return task;
        }
    }

    internal static bool Keep(GameServer server, Task<ServerDetails> details, DateTime at) =>
        !ServerBrowser.IsGatewayGame(server.Game)
        || !details.IsCompleted
        || (details.IsCompletedSuccessfully && (details.Result.Players.Count > 0 || server.Game == "bfv") && DateTime.UtcNow - at < LiveDetailsFor);

    public Task<IReadOnlyDictionary<string, ServerPlayer>> GetRosterAsync(GameServer server)
    {
        var key = $"{server.Game}/{server.Guid}";
        lock (_gate)
        {
            if (_rosters.TryGetValue(key, out var kept) && !kept.List.IsFaulted && DateTime.UtcNow - kept.At < TimeSpan.FromMinutes(1)) return kept.List;
            var task = Task.Run<IReadOnlyDictionary<string, ServerPlayer>>(async () =>
            {
                try
                {
                    var players = await browser.GetBattlelogPlayersAsync(server.Game, server.Guid).ConfigureAwait(false);
                    return players.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
                {
                    return new Dictionary<string, ServerPlayer>();
                }
            });
            _rosters[key] = (task, DateTime.UtcNow);
            return task;
        }
    }

    public static ServerDetails Details(GameServer server) =>
        new(server, null, null, Array.Empty<(string, string?)>(),
            server.PlayerList.Select(p => new ServerPlayer(p.Name, p.Team, p.SquadLabel, p.Score, p.Kills, p.Deaths,
                p.Ping is > 0 and < 9999 ? p.Ping : null, p.Rank, p.Type)).ToList());
}
