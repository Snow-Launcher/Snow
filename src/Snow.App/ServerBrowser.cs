using System.Globalization;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;
using Snow.Content.Servers;
using Snow.Core.Auth;
using Snow.Core.Battlelog;

namespace Snow.App;

[Flags]
public enum ServerSource { None = 0, Bflist = 1, Battlelog = 2, Gateway = 4, Blaze = 8 }

public enum ServerIdKind { Guid, GameId, Address }

public sealed record GameServer(
    string Game, string Id, string Name, string Ip, int Port, int Players, int MaxPlayers, int Queue,
    string? Map, string? MapLabel, string? Mode, bool Password, bool? Ranked, bool? PunkBuster,
    string? Region, string? Country, ServerSource Sources, IReadOnlyList<BflistPlayer> PlayerList)
{
    public int? Ping { get; init; }

    public int? SpectatorSlots { get; init; }

    public int? QueueSlots { get; init; }

    public int? Reserved { get; init; }

    public int? TickRate { get; init; }
    public bool? FairFight { get; init; }
    public string? Preset { get; init; }
    public (int Current, int Max)? Commanders { get; init; }

    public IReadOnlyList<int?> Tickets { get; init; } = Array.Empty<int?>();

    public int? TicketsOf(int team) => team >= 1 && team <= Tickets.Count ? Tickets[team - 1] : null;

    public IReadOnlyList<string> Friends { get; init; } = Array.Empty<string>();

    public string? GameId { get; init; }

    public ServerIdKind IdKind { get; init; }

    public string? Guid => IdKind == ServerIdKind.Guid ? Id : null;

    public string? ModeLabel => ServerBrowser.Label(Mode);

    public GameServer WithBattlelog(BattlelogListedServer? bl) => bl is null ? this : this with
    {
        TickRate = bl.TickRate > 0 ? bl.TickRate : null,
        FairFight = bl.FairFight,
        Preset = ServerBrowser.PresetName(bl.Preset),
        Commanders = bl.Commanders.Max > 0 ? bl.Commanders : null,
    };

    public GameServer WithBlaze(BlazeServer? blaze, bool countPlayers) => blaze is null ? this : this with
    {
        Players = countPlayers ? blaze.Playing : Players,
        Queue = countPlayers ? blaze.Queued : Queue,
        MaxPlayers = countPlayers && blaze.MaxPlayers > 0 ? blaze.MaxPlayers : MaxPlayers,
        Password = Password || blaze.Password,
        Ranked = Ranked ?? blaze.Ranked,
        PunkBuster = PunkBuster ?? blaze.PunkBuster,
        GameId = blaze.GameId.ToString(CultureInfo.InvariantCulture),
        QueueSlots = QueueSlots ?? (blaze.QueueSlots > 0 ? blaze.QueueSlots : null),
        SpectatorSlots = SpectatorSlots ?? (blaze.SpectatorSlots > 0 ? blaze.SpectatorSlots : null),
        Reserved = blaze.Reserved > 0 ? blaze.Reserved : null,
        TickRate = TickRate ?? blaze.TickRate,
        FairFight = FairFight ?? blaze.FairFight,
        Preset = Preset ?? ServerBrowser.PresetName(blaze.Preset),
        Commanders = Commanders ?? (blaze.CommanderSlots > 0 ? (blaze.Commanders, blaze.CommanderSlots) : null),
        Sources = Sources | ServerSource.Blaze,
    };

    public string DisplayName => ServerBrowser.Tidy(Name);
    public int Free => Math.Max(0, MaxPlayers - Players);
    public string Address => $"{Ip}:{Port}";
}

public sealed record ServerListResult(IReadOnlyList<GameServer> Servers, IReadOnlyList<string> Problems)
{
    public DateTime? KeptFrom { get; init; }
}

public sealed record ServerFilter
{
    public string? Text { get; init; }
    public string? Mode { get; init; }
    public string? Map { get; init; }
    public string? Region { get; init; }
    public int MinFree { get; init; }
    public bool IncludeEmpty { get; init; }
    public bool NoPassword { get; init; }
    public bool? Ranked { get; init; }
    public bool? PunkBuster { get; init; }
    public bool FriendsOnly { get; init; }
}

public enum ServerSort { Players, Name, Map, Ping }

public enum PlayerState { Playing, Joining, Reserved, Queued, Spectating, Commander, TeamUnknown }

public sealed record ServerPlayer(string Name, int Team, string? Squad, int Score, int Kills, int Deaths, int? Ping, int Rank = 0, int Type = 0)
{
    public PlayerState State { get; init; } = StateOf(Team, Type);

    public static PlayerState StateOf(int team, int type) => type switch
    {
        1 => PlayerState.Spectating,
        2 or 3 => PlayerState.Commander,
        _ => team > 0 ? PlayerState.Playing : PlayerState.Joining,
    };

    public static string Label(PlayerState state) => state switch
    {
        PlayerState.Playing => "Playing",
        PlayerState.Joining => "Joining",
        PlayerState.Reserved => "Slot reserved",
        PlayerState.Queued => "In the queue",
        PlayerState.Spectating => "Spectating",
        PlayerState.Commander => "Commander",
        _ => "Team unknown",
    };

    public static PlayerState StateOf(BlazePlayerState state) => state switch
    {
        BlazePlayerState.Reserved => PlayerState.Reserved,
        BlazePlayerState.Queued => PlayerState.Queued,
        BlazePlayerState.Connecting => PlayerState.Joining,
        _ => PlayerState.Playing,
    };

    public string? PersonaId { get; init; }

    public string? ClanTag { get; init; }

    public DateTimeOffset? JoinedAt { get; init; }

    public bool Premium { get; init; }

    public string? AccountName { get; init; }

    public string? GravatarMd5 { get; init; }
}

public sealed class PlayerIndex
{
    public static readonly PlayerIndex Empty = new([]);

    private readonly Dictionary<string, ServerPlayer> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ServerPlayer> _byName = new(StringComparer.OrdinalIgnoreCase);

    public PlayerIndex(IEnumerable<ServerPlayer> players)
    {
        foreach (var p in players)
        {
            if (p.PersonaId is { Length: > 0 } id) _byId.TryAdd(id, p);
            _byName.TryAdd(p.Name, p);
        }
    }

    public int Count => _byName.Count;

    public ServerPlayer? Find(ServerPlayer player)
    {
        if (player.PersonaId is { Length: > 0 } id && _byId.TryGetValue(id, out var byId)) return byId;
        return _byName.GetValueOrDefault(player.Name) is { } byName && (player.PersonaId is not { Length: > 0 } || byName.PersonaId is not { Length: > 0 })
            ? byName : null;
    }

    public ServerPlayer? Find(string name) => _byName.GetValueOrDefault(name);
}

public sealed record ServerDetails(GameServer Server, string? Description, string? Message,
    IReadOnlyList<(string Map, string? Mode)> Rotation, IReadOnlyList<ServerPlayer> Players)
{
    public ServerRules? Rules { get; init; }

    public IReadOnlyList<RotationEntry> RotationEntries { get; init; } = Array.Empty<RotationEntry>();

    public string? PlayersProblem { get; init; }
}

public sealed record RotationEntry(string MapCode, string Map, string? Mode, bool Current, bool Next);

public sealed record ServerRules(string? Preset, int? TickRate, bool FairFight, IReadOnlyList<ServerRule> Settings);

public sealed record ServerRule(string Label, string Value);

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
    private Bf1Blaze? _blaze;
    private string? _blazeAccount;
    private readonly HashSet<string> _blazeNotOwned = new(StringComparer.Ordinal);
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
            _blaze?.Dispose();
            _blaze = null;
            _blazeAccount = null;
            _gateways.Clear();
        }
    }

    public Task<ServerListResult> ListAsync(string game, CancellationToken cancellationToken = default) =>
        ListAsync(game, withBattlelog: true, cancellationToken);

    public async Task<ServerListResult> ListAsync(string game, bool withBattlelog, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        if (IsGatewayGame(game)) return new ServerListResult(await GatewayListAsync(game, problems, cancellationToken).ConfigureAwait(false), problems);
        var bflistTask = BflistAsync(game, problems, cancellationToken);
        var blazeTask = HasBlazeList(game) && withBattlelog ? BlazeListAsync(game, problems, cancellationToken)
            : Task.FromResult<IReadOnlyList<BlazeServer>>(Array.Empty<BlazeServer>());
        await Task.WhenAll(bflistTask, blazeTask).ConfigureAwait(false);
        return new ServerListResult(Merge(game, bflistTask.Result, Array.Empty<BattlelogListedServer>(), blazeTask.Result), problems);
    }

    public static bool HasBlazeList(string game) => game is "bf3" or "bf4" or "bfh";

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
            BlazeServerList? created = game switch
            {
                "bf3" => BlazeServerList.Bf3(Bf3SignInAsync),
                "bf4" => BlazeServerList.Bf4(token => _session.GetAuthCodeForAsync(account, BlazeServerList.Bf4ClientId, token)),
                "bfh" => BlazeServerList.Bfh(token => _session.GetAuthCodeForAsync(account, BlazeServerList.BfhClientId, token)),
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

    public static string CantJoinYet(string game) =>
        $"Snow can't join {GameName(game)} servers yet. Join from the Battlefield launcher.";

    public static bool CanJoin(GameServer server) => !IsGatewayGame(server.Game) && server.Guid is not null;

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

    private SpartaGateway? Gateway(string game)
    {
        var account = _session.Store.GetActiveId();
        if (account is null) return null;
        lock (_gatewayLock)
        {
            if (_gatewayAccount != account)
            {
                _gateways.Clear();
                _gatewayAccount = account;
            }
            if (!_gateways.TryGetValue(game, out var gateway))
            {
                gateway = new SpartaGateway(game == "bfv" ? SpartaGame.Bfv : SpartaGame.Bf1, token => _session.GetAuthCodeAsync(SpartaGateway.ClientId, token));
                _gateways[game] = gateway;
            }
            return gateway;
        }
    }

    private async Task<IReadOnlyList<GameServer>> GatewayListAsync(string game, List<string> problems, CancellationToken cancellationToken)
    {
        if (Gateway(game) is not { } gateway)
        {
            problems.Add($"Not signed in: {GameName(game)}'s servers need an EA account (snow login)");
            return Array.Empty<GameServer>();
        }
        try
        {
            return (await gateway.ListPopulatedAsync(cancellationToken).ConfigureAwait(false)).Select(s => FromGateway(game, s)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or SpartaGatewayException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            problems.Add($"EA's Battlefield service didn't answer ({ex.Message})");
            return Array.Empty<GameServer>();
        }
    }

    internal static GameServer FromGateway(string game, SpartaServer s) =>
        new GameServer(game, s.Guid ?? s.GameId, s.Name, "", 0, s.Players, s.MaxPlayers, s.Queue, s.Map, s.MapLabel, s.Mode, s.Password, s.Ranked, null,
            s.Region, s.Country, ServerSource.Gateway, Array.Empty<BflistPlayer>())
        {
            GameId = s.GameId,
            IdKind = s.Guid is null ? ServerIdKind.GameId : ServerIdKind.Guid,
            SpectatorSlots = s.SpectatorSlots > 0 ? s.SpectatorSlots : null,
            QueueSlots = s.QueueSlots > 0 ? s.QueueSlots : null,
            TickRate = s.TickRate,
            Preset = s.Official ? "Official" : s.Preset,
        };

    private async Task<ServerDetails> GatewayDetailsAsync(GameServer server, IReporter? reporter, CancellationToken cancellationToken)
    {
        var gameId = server.GameId;
        SpartaServerDetails? details = null;
        var gateway = Gateway(server.Game);
        if (gateway is not null && gameId is null)
        {
            try
            {
                gameId = (await gateway.ListPopulatedAsync(cancellationToken).ConfigureAwait(false))
                    .FirstOrDefault(s => string.Equals(s.Guid ?? s.GameId, server.Id, StringComparison.OrdinalIgnoreCase))?.GameId;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Finding the server at EA", ex); }
        }
        var playersTask = server.Game == "bf1"
            ? Bf1PlayersAsync(gameId, reporter, cancellationToken)
            : Task.FromResult<(IReadOnlyList<ServerPlayer>, string?)>((Array.Empty<ServerPlayer>(), "Snow can't list Battlefield V's players yet; EA shows them only inside the game."));
        if (gateway is not null && gameId is not null)
        {
            try { details = await gateway.GetDetailsAsync(gameId, cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, "Reading the server's details from EA", ex); }
        }
        var (players, problem) = await playersTask.ConfigureAwait(false);
        return GatewayDetails(server, details, players) with { PlayersProblem = problem };
    }

    private async Task<(IReadOnlyList<ServerPlayer> Players, string? Problem)> Bf1PlayersAsync(string? gameId, IReporter? reporter, CancellationToken cancellationToken)
    {
        if (gameId is null || !long.TryParse(gameId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return (Array.Empty<ServerPlayer>(), "EA didn't say which game this server runs, so its players can't be looked up.");
        try
        {
            return await BlazePlayersAsync(id, cancellationToken).ConfigureAwait(false) is { } players
                ? (FromBlaze(players), null)
                : (Array.Empty<ServerPlayer>(), "EA lists the players only to accounts that own Battlefield 1, and none of your saved accounts does.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter?.Info($"Battlefield 1 players: EA's server didn't answer ({ex.Message}).");
            if (ex is not (BlazeException or IOException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException
                or HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException))
                Fallback.Report(reporter, "Reading the players from Battlefield 1's server", ex);
            return (Array.Empty<ServerPlayer>(), $"Couldn't get the players from EA ({ex.Message.TrimEnd('.')}). Open the server again in a moment to retry.");
        }
    }

    private async Task<IReadOnlyList<BlazePlayer>?> BlazePlayersAsync(long gameId, CancellationToken cancellationToken)
    {
        var accounts = await _session.Store.ListAsync(cancellationToken).ConfigureAwait(false);
        List<string> candidates;
        lock (_gatewayLock) candidates = BlazeCandidates(_blazeAccount, _session.Store.GetActiveId(), accounts, _blazeNotOwned).ToList();
        foreach (var account in candidates)
        {
            Bf1Blaze blaze;
            lock (_gatewayLock)
            {
                if (_blaze is null || _blazeAccount != account)
                {
                    _blaze?.Dispose();
                    _blaze = new Bf1Blaze(token => _session.GetAuthCodeForAsync(account, Bf1Blaze.ClientId, token));
                    _blazeAccount = account;
                }
                blaze = _blaze;
            }
            try
            {
                return await blaze.PlayersAsync(gameId, cancellationToken).ConfigureAwait(false);
            }
            catch (BlazeException ex) when (ex.ErrorCode == Bf1Blaze.NoEntitlement)
            {
                lock (_gatewayLock) _blazeNotOwned.Add(account);
            }
        }
        return null;
    }

    internal static IEnumerable<string> BlazeCandidates(string? connected, string? active, IEnumerable<AccountSummary> accounts, IReadOnlySet<string> notOwned)
    {
        var usable = accounts.Where(a => (a.TokenValid || a.Renewable) && a.ReadError is null && !notOwned.Contains(a.Id)).Select(a => a.Id).ToList();
        return new[] { connected, active }.OfType<string>().Where(usable.Contains).Concat(usable).Distinct(StringComparer.Ordinal);
    }

    internal static IReadOnlyList<ServerPlayer> WithBlazeStates(IReadOnlyList<ServerPlayer> players, IReadOnlyList<BlazePlayer> blaze)
    {
        if (blaze.Count == 0) return players;
        var fromBlaze = FromBlaze(blaze).Select(p => p is { State: PlayerState.Playing, Team: 0 } ? p with { State = PlayerState.TeamUnknown } : p).ToList();
        if (players.Count == 0) return fromBlaze;
        var byBlaze = new PlayerIndex(fromBlaze);
        var result = players.Select(p => p.State == PlayerState.TeamUnknown && byBlaze.Find(p) is { State: not PlayerState.TeamUnknown } b
            ? p with { State = b.State, JoinedAt = p.JoinedAt ?? b.JoinedAt } : p).ToList();
        var listed = new PlayerIndex(players);
        result.AddRange(fromBlaze.Where(b => b.State is PlayerState.Joining or PlayerState.Reserved or PlayerState.Queued && listed.Find(b) is null));
        return result;
    }

    internal static IReadOnlyList<ServerPlayer> FromBlaze(IReadOnlyList<BlazePlayer> players) =>
        players.Select(p => new ServerPlayer(p.Name, p.Team, null, 0, 0, 0, p.Ping, p.Rank)
        {
            PersonaId = p.PersonaId > 0 ? p.PersonaId.ToString(CultureInfo.InvariantCulture) : null,
            JoinedAt = p.JoinedAt,
            Premium = p.Premium,
            State = ServerPlayer.StateOf(p.State),
        }).ToList();

    internal static ServerDetails GatewayDetails(GameServer server, SpartaServerDetails? details, IReadOnlyList<ServerPlayer> players)
    {
        if (details is null) return new ServerDetails(server, null, null, Array.Empty<(string, string?)>(), players);
        var live = FromGateway(server.Game, details.Server) with { Friends = server.Friends };
        var current = details.Rotation.ToList().FindIndex(r => string.Equals(r.Map, live.MapLabel, StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.Mode, live.Mode, StringComparison.OrdinalIgnoreCase));
        var next = current >= 0 && details.Rotation.Count > 1 ? (current + 1) % details.Rotation.Count : -1;
        var entries = details.Rotation.Select((r, i) => new RotationEntry(r.Map, r.Map, r.Mode, i == current, i == next && i != current)).ToList();
        var rules = new ServerRules(live.Preset, live.TickRate, details.FairFight,
            details.Settings.Select(s => new ServerRule(SpartaGateway.Pretty(s.Name) ?? s.Name, SpartaGateway.Pretty(s.Value) ?? s.Value)).ToList());
        return new ServerDetails(live, details.Server.Description, null, details.Rotation.Select(r => (r.Map, r.Mode)).ToList(), players)
        {
            Rules = rules,
            RotationEntries = entries,
        };
    }

    public static IReadOnlyList<GameServer> Merge(string game, IReadOnlyList<BflistServer> bflist, IReadOnlyList<BattlelogListedServer> battlelog,
        IReadOnlyList<BlazeServer>? blaze = null)
    {
        var inBlaze = (blaze ?? []).GroupBy(b => b.Guid, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byGuid = battlelog.GroupBy(b => b.Guid, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var modeNames = new Dictionary<string, string>();
        var mapLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bflist)
        {
            if (b.Map is { Length: > 0 } map && b.MapLabel is { Length: > 0 } label) mapLabels.TryAdd(map, label);
            if (byGuid.TryGetValue(b.Guid, out var bl) && bl.ModeCode is { } code && b.GameType is { Length: > 0 } type) modeNames.TryAdd(code, type);
        }

        var result = new List<GameServer>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bflist)
        {
            var key = b.Guid.Length > 0 ? b.Guid : $"{b.Ip}:{b.Port}";
            if (!seen.Add(key)) continue;
            byGuid.TryGetValue(b.Guid, out var bl);
            result.Add(new GameServer(game, key, b.Name, b.Ip, b.Port, b.NumPlayers, b.MaxPlayers, bl?.Queue ?? 0,
                b.Map, b.MapLabel ?? Snow.Core.Game.MapNames.Of(game, b.Map), b.GameType ?? ModeOf(game, bl?.ModeCode, modeNames), b.Password || bl?.Password == true, b.Ranked ?? bl?.Ranked, b.PunkBuster ?? bl?.PunkBuster,
                b.Region ?? (bl is null ? null : BattlelogServerList.RegionName(bl.RegionCode)), b.Country ?? bl?.Country,
                bl is null ? ServerSource.Bflist : ServerSource.Bflist | ServerSource.Battlelog, b.Players)
                { IdKind = b.Guid.Length > 0 ? ServerIdKind.Guid : ServerIdKind.Address, SpectatorSlots = bl?.SpectatorSlots, QueueSlots = bl is { QueueSlots: > 0 } q ? q.QueueSlots : null, Tickets = WholeTickets(b.Teams) }
                .WithBattlelog(bl).WithBlaze(inBlaze.GetValueOrDefault(key), countPlayers: false));
        }
        foreach (var bl in battlelog)
        {
            if (!seen.Add(bl.Guid)) continue;
            result.Add(new GameServer(game, bl.Guid, bl.Name, bl.Ip, bl.Port, bl.Players, bl.MaxPlayers, bl.Queue,
                bl.Map, (bl.Map is null ? null : mapLabels.GetValueOrDefault(bl.Map)) ?? Snow.Core.Game.MapNames.Of(game, bl.Map), ModeOf(game, bl.ModeCode, modeNames),
                bl.Password, bl.Ranked, bl.PunkBuster, BattlelogServerList.RegionName(bl.RegionCode), bl.Country, ServerSource.Battlelog,
                Array.Empty<BflistPlayer>()) { SpectatorSlots = bl.SpectatorSlots, QueueSlots = bl.QueueSlots > 0 ? bl.QueueSlots : null }
                .WithBattlelog(bl).WithBlaze(inBlaze.GetValueOrDefault(bl.Guid), countPlayers: true));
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

    private static string? ModeOf(string game, string? code, Dictionary<string, string> fromBflist) =>
        code is null ? null
            : fromBflist.GetValueOrDefault(code) ?? (game == "bf4" ? BattlelogServerList.Bf4ModeName(code) : null) ?? BattlelogServerList.ModeLabel(code);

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

    public static IEnumerable<GameServer> Sort(IEnumerable<GameServer> servers, ServerSort sort)
    {
        var friendsFirst = servers.OrderByDescending(s => s.Friends.Count > 0);
        return sort switch
        {
            ServerSort.Name => friendsFirst.ThenBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase),
            ServerSort.Map => friendsFirst.ThenBy(s => s.MapLabel ?? s.Map ?? "~", StringComparer.OrdinalIgnoreCase).ThenByDescending(s => s.Players),
            ServerSort.Ping => friendsFirst.ThenBy(s => s.Ping ?? int.MaxValue).ThenByDescending(s => s.Players),
            _ => friendsFirst.ThenByDescending(s => s.Players).ThenByDescending(s => s.Queue).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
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
        if (game is not ("bf3" or "bf4" or "bfh")) return null;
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
        if (game is not ("bf3" or "bf4" or "bfh")) return false;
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
        if (game is not ("bf3" or "bf4" or "bfh") || await _session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is not { } battlelog) return [];
        return ReadPlayers(await battlelog.GetXhrAsync($"/{game}/servers/getPlayersOnServer/pc/{serverGuid}/", cancellationToken).ConfigureAwait(false));
    }

    public async Task<string?> PlayerGravatarAsync(string game, string playerName, CancellationToken cancellationToken = default)
    {
        if (game is not ("bf3" or "bf4" or "bfh")) return null;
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

    public static string? ProfileUrl(string game, string playerName) => game is "bf3" or "bf4" or "bfh"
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
            Mode: server.Game == "bf4" ? Label(BattlelogServerList.Bf4ModeName(r.Item2) ?? r.Item2)
                : BattlelogServerList.ModeLabel(r.Item2) ?? Label(r.Item2))).ToList();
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

    internal static ulong? ReadGameId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                !server.TryGetProperty("gameId", out var id)) return null;
            return id.ValueKind switch
            {
                JsonValueKind.Number when id.TryGetUInt64(out var n) => n,
                JsonValueKind.String when ulong.TryParse(id.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
                _ => null,
            };
        }
        catch (JsonException) { return null; }
    }

    internal static (IReadOnlyList<ServerPlayer> Players, IReadOnlyList<int?> Tickets, int MaxPlayers) ReadLive(System.Text.Json.Nodes.JsonObject live)
    {
        var players = new List<ServerPlayer>();
        if (live["teamInfo"] is System.Text.Json.Nodes.JsonObject teams)
            foreach (var (teamKey, team) in teams)
            {
                if (!int.TryParse(teamKey, NumberStyles.None, CultureInfo.InvariantCulture, out var teamId) || team?["players"] is not System.Text.Json.Nodes.JsonObject members) continue;
                foreach (var (personaId, p) in members)
                {
                    if (p is null || (string?)p["name"] is not { Length: > 0 } name) continue;
                    players.Add(new ServerPlayer(name, teamId, SquadNames.Of((int?)p["squad"] ?? 0), (int)Math.Min(int.MaxValue, (long?)p["score"] ?? 0),
                        (int?)p["kills"] ?? 0, (int?)p["deaths"] ?? 0, null, (int?)p["rank"] ?? 0)
                    {
                        PersonaId = personaId,
                        ClanTag = (string?)p["tag"] is { Length: > 0 } tag ? tag : null,
                    });
                }
            }
        var score = live["conquest"] ?? live["deathmatch"];
        var tickets = new List<int?>();
        if (score is System.Text.Json.Nodes.JsonObject byTeam)
            for (var team = 1; byTeam[team.ToString(CultureInfo.InvariantCulture)] is { } t; team++)
                tickets.Add((int?)t["tickets"] ?? (int?)t["kills"]);
        else if (live["rush"]?["attackers"] is { } attackers && (int?)attackers["team"] is { } attackerTeam and > 0)
            for (var team = 1; team <= Math.Max(2, attackerTeam); team++)
                tickets.Add(team == attackerTeam ? (int?)attackers["tickets"] : null);
        return (players, tickets, (int?)live["maxPlayers"] ?? 0);
    }

    internal static (int Current, int Next) ReadRotationPosition(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                !server.TryGetProperty("maps", out var maps) || maps.ValueKind != JsonValueKind.Object) return (-1, -1);
            var current = maps.TryGetProperty("currentMapIndex", out var c) && TryNumber(c, out var cn) ? cn : -1;
            var next = maps.TryGetProperty("nextMapIndex", out var n) && TryNumber(n, out var nn) ? nn : -1;
            return (current, next);
        }
        catch (JsonException) { return (-1, -1); }
    }

    private static readonly (string Code, string Label, char Kind)[] SettingCodes =
    [
        ("vgmc", "Tickets", '%'), ("vvsa", "Vehicles", 's'), ("vvsd", "Vehicle spawn delay", '%'), ("vbdm", "Bullet damage", '%'),
        ("vshe", "Soldier health", '%'), ("vprt", "Respawn time", '%'), ("vrhe", "Health regeneration", 's'), ("vffi", "Friendly fire", 's'),
        ("vkca", "Kill cam", 's'), ("vmin", "Minimap", 's'), ("vmsp", "Minimap spotting", 's'), ("v3sp", "3D spotting", 's'),
        ("vhud", "HUD", 's'), ("v3ca", "3rd-person vehicle camera", 's'), ("vnta", "Enemy name tags", 's'), ("vaba", "Team balance", 's'),
        ("vcmd", "Commander", 's'), ("vtkk", "Kick after team kills", 'n'), ("vnit", "Idle kick", 't'),
    ];

    internal static string? PresetName(int preset) => preset switch
    {
        1 => "Normal", 2 => "Hardcore", 4 => "Infantry only", 8 => "Custom", 16 => "Classic", _ => null,
    };

    internal static string? PresetName(string? preset) => preset?.ToUpperInvariant() switch
    {
        "NORMAL" => "Normal", "HARDCORE" or "HCNOMAP" => "Hardcore", "INFANTRY" => "Infantry only", "CUSTOM" => "Custom", "CLASSIC" => "Classic", _ => null,
    };

    internal static ServerRules? ReadRules(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                server.ValueKind != JsonValueKind.Object) return null;
            var settings = new List<ServerRule>();
            if (server.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Object)
                foreach (var (code, label, kind) in SettingCodes)
                {
                    if (!s.TryGetProperty(code, out var v) || !TryNumber(v, out var n)) continue;
                    settings.Add(new ServerRule(label, kind switch
                    {
                        '%' => $"{n} %",
                        's' => n != 0 ? "On" : "Off",
                        'n' => n > 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "Off",
                        _ => n > 0 ? Duration(n) : "Off",
                    }));
                }
            var preset = server.TryGetProperty("preset", out var p) && TryNumber(p, out var pn) ? PresetName(pn) : null;
            int? tickRate = server.TryGetProperty("tickRate", out var t) && TryNumber(t, out var tn) && tn > 0 ? tn : null;
            var fairFight = server.TryGetProperty("fairfight", out var f) && TryNumber(f, out var fn) && fn == 1;
            return new ServerRules(preset, tickRate, fairFight, settings);
        }
        catch (JsonException) { return null; }
    }

    internal static string Duration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} s",
        < 3600 => seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} s",
        _ => (seconds % 3600 / 60) is var minutes and > 0 ? $"{seconds / 3600} h {minutes} min" : $"{seconds / 3600} h",
    };

    private static bool TryNumber(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out number),
            JsonValueKind.String => int.TryParse(value.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out number),
            _ => false,
        };
    }

    internal static (string? Description, string? Message) ReadShowPage(string json, List<(string, string?)> rotation)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                server.ValueKind != JsonValueKind.Object) return (null, null);
            string? description = null, message = null;
            if (server.TryGetProperty("extendedInfo", out var info) && info.ValueKind == JsonValueKind.Object)
            {
                description = PlainText(Text(info, "desc"));
                message = PlainText(Text(info, "message"));
            }
            if (server.TryGetProperty("maps", out var maps) && maps.ValueKind == JsonValueKind.Object &&
                maps.TryGetProperty("maps", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var m in list.EnumerateArray())
                    if (Text(m, "map") is { } map) rotation.Add((map, Text(m, "mapMode")));
            return (description, message);
        }
        catch (JsonException) { return (null, null); }
    }

    internal static IEnumerable<string> ReadPlayerNames(string json) => ReadPlayers(json).Select(p => p.Name);

    internal static IReadOnlyList<ServerPlayer> ReadPlayers(string json)
    {
        var found = new List<ServerPlayer>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("players", out var players) || players.ValueKind != JsonValueKind.Array) return found;
            foreach (var p in players.EnumerateArray())
            {
                if (!p.TryGetProperty("persona", out var persona) || persona.ValueKind != JsonValueKind.Object) continue;
                var user = persona.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? u : default;
                var account = user.ValueKind == JsonValueKind.Object ? Text(user, "username") : null;
                var name = Text(persona, "personaName") ?? account;
                if (name is null) continue;
                found.Add(new ServerPlayer(name, 0, null, 0, 0, 0, null)
                {
                    State = PlayerState.TeamUnknown,
                    PersonaId = Text(persona, "personaId") ?? Text(p, "personaId"),
                    ClanTag = Text(persona, "clanTag"),
                    AccountName = account,
                    GravatarMd5 = user.ValueKind == JsonValueKind.Object && Text(user, "gravatarMd5") is { Length: 32 } md5 ? md5 : null,
                });
            }
        }
        catch (JsonException) { }
        return found;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString() is { Length: > 0 } s ? s.Trim() : null, JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static bool Has(string? value, string part) =>
        value is not null && Squash(value).Contains(Squash(part), StringComparison.OrdinalIgnoreCase);

    private static string Squash(string s) => s.Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);

    private static string? PlainText(string? html) =>
        html is null ? null : System.Net.WebUtility.HtmlDecode(Tags().Replace(html, "")).Trim() is { Length: > 0 } text ? text : null;

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    public static string Tidy(string name) => Spaces().Replace(name, " ").Trim();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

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
