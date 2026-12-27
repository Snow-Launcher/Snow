using Snow.Content.Servers;

namespace Snow.App;

[Flags]
public enum ServerSource { None = 0, Bflist = 1, Gateway = 4, Blaze = 8 }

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

    public GameServer WithBlaze(BlazeServer? blaze, bool countPlayers) => blaze is null ? this : this with
    {
        Players = countPlayers ? blaze.Playing : Players,
        Queue = blaze.Queued,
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

    public int Bots => PlayerList.Count(p => IsBot(Game, p));

    public int People => Math.Max(0, Players - Bots);

    public string? BotsText => Bots switch { 0 => null, 1 => "1 bot", var n => $"{n} bots" };

    public GameServer WithoutBots() => Bots == 0 ? this : this with { Players = People, PlayerList = PlayerList.Where(p => !IsBot(Game, p)).ToList() };

    public static bool IsBot(string game, BflistPlayer player) => game == "vu" && player.Ping == NoPing && player.Team > 0;

    private const int NoPing = 65535;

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

    public bool Bot { get; init; }

    public static ServerPlayer FromBflist(string game, BflistPlayer p) =>
        new(p.Name, p.Team, p.SquadLabel, p.Score, p.Kills, p.Deaths, p.Ping is > 0 and < 9999 ? p.Ping : null, p.Rank, p.Type)
        { Bot = GameServer.IsBot(game, p) };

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
