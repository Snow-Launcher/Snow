using Snow.Core.Game;

namespace Snow.App;

public enum ServerSize { UpTo16, UpTo32, UpTo48, Over48 }

public sealed record ServerListFilter
{
    public IReadOnlyList<string> Modes { get; init; } = [];
    public IReadOnlyList<string> HiddenMaps { get; init; } = [];
    public bool OwnedMapsOnly { get; init; }
    public int MinPlayers { get; init; }
    public int MinFree { get; init; }
    public bool HideEmpty { get; init; }
    public bool HideFull { get; init; }
    public bool CountBots { get; init; }
    public IReadOnlyList<ServerSize> Sizes { get; init; } = [];
    public IReadOnlyList<string> Regions { get; init; } = [];
    public int? MaxPing { get; init; }
    public bool? Ranked { get; init; }
    public bool? Password { get; init; }
    public bool? PunkBuster { get; init; }
    public bool? FairFight { get; init; }
    public IReadOnlyList<int> TickRates { get; init; } = [];
    public IReadOnlyList<string> Presets { get; init; } = [];
    public bool FriendsOnly { get; init; }
    public ServerSort Sort { get; init; }

    public int Count => new[]
    {
        Modes.Count > 0, HiddenMaps.Count > 0, OwnedMapsOnly, MinPlayers > 0, MinFree > 0, HideEmpty, HideFull, CountBots, Sizes.Count > 0,
        Regions.Count > 0, MaxPing is not null, Ranked is not null, Password is not null, PunkBuster is not null, FairFight is not null,
        TickRates.Count > 0, Presets.Count > 0, FriendsOnly,
    }.Count(on => on);

    public bool Equals(ServerListFilter? other) =>
        other is not null &&
        Modes.SequenceEqual(other.Modes) && HiddenMaps.SequenceEqual(other.HiddenMaps) && OwnedMapsOnly == other.OwnedMapsOnly &&
        MinPlayers == other.MinPlayers && MinFree == other.MinFree && HideEmpty == other.HideEmpty && HideFull == other.HideFull && CountBots == other.CountBots &&
        Sizes.SequenceEqual(other.Sizes) && Regions.SequenceEqual(other.Regions) && MaxPing == other.MaxPing && Ranked == other.Ranked &&
        Password == other.Password && PunkBuster == other.PunkBuster && FairFight == other.FairFight &&
        TickRates.SequenceEqual(other.TickRates) && Presets.SequenceEqual(other.Presets) && FriendsOnly == other.FriendsOnly && Sort == other.Sort;

    public override int GetHashCode() => HashCode.Combine(Count, MinPlayers, MinFree, MaxPing, Ranked, Password, PunkBuster, FairFight);

    public static bool Matches(GameServer s, ServerListFilter f, IReadOnlySet<int>? ownedPacks) =>
        (!f.HideEmpty || Counted(s, f) > 0) &&
        (!f.HideFull || s.Players < s.MaxPlayers) &&
        Counted(s, f) >= f.MinPlayers &&
        s.Free >= f.MinFree &&
        (f.Sizes.Count == 0 || f.Sizes.Contains(SizeOf(s.MaxPlayers))) &&
        (f.Modes.Count == 0 || (s.ModeLabel is { } mode && f.Modes.Contains(mode, StringComparer.OrdinalIgnoreCase))) &&
        (MapKey(s) is not { } map || !f.HiddenMaps.Contains(map, StringComparer.OrdinalIgnoreCase)) &&
        (!f.OwnedMapsOnly || ownedPacks is null || MapNames.PackOf(s.Map) is not { } pack || ownedPacks.Contains(pack)) &&
        (f.Regions.Count == 0 || (s.Region is { } region && f.Regions.Contains(ServerBrowser.RegionLabel(region), StringComparer.OrdinalIgnoreCase))) &&
        (f.MaxPing is not { } maxPing || s.Ping is not { } ping || ping <= maxPing) &&
        (f.Ranked is not { } ranked || s.Ranked == ranked) &&
        (f.Password is not { } password || s.Password == password) &&
        (f.PunkBuster is not { } punkBuster || s.PunkBuster == punkBuster) &&
        (f.FairFight is not { } fairFight || s.FairFight == fairFight) &&
        (f.TickRates.Count == 0 || (s.TickRate is { } tickRate && f.TickRates.Contains(tickRate))) &&
        (f.Presets.Count == 0 || (s.Preset is { } preset && f.Presets.Contains(preset, StringComparer.OrdinalIgnoreCase))) &&
        (!f.FriendsOnly || s.Friends.Count > 0);

    private static int Counted(GameServer s, ServerListFilter f) => f.CountBots ? s.Players : s.People;

    public static ServerSize SizeOf(int maxPlayers) => maxPlayers switch
    {
        <= 16 => ServerSize.UpTo16,
        <= 32 => ServerSize.UpTo32,
        <= 48 => ServerSize.UpTo48,
        _ => ServerSize.Over48,
    };

    public static string? MapKey(GameServer s) => s.Map ?? s.MapLabel;
}

public sealed record SharedServerFilter
{
    public bool HideEmpty { get; init; }
    public bool HideFull { get; init; }
    public bool HidePassword { get; init; }
    public bool RankedOnly { get; init; }
    public string? Region { get; init; }
    public string? Mode { get; init; }
    public string? Map { get; init; }
    public int? MaxPing { get; init; }

    public ServerListFilter ForGame(string game) => new()
    {
        HideEmpty = HideEmpty,
        HideFull = HideFull,
        Password = HidePassword ? false : null,
        Ranked = RankedOnly ? true : null,
        Regions = Region is { } region ? [region] : [],
        Modes = Mode is { } mode ? [mode] : [],
        MaxPing = MaxPing,
        HiddenMaps = Map is { } map && MapNames.Known(game).Any(m => IsMap(m, map))
            ? MapNames.Known(game).Where(m => !IsMap(m, map)).Select(m => m.Code).ToList()
            : [],
    };

    private static bool IsMap((string Code, string Name) known, string map) =>
        string.Equals(known.Name, map, StringComparison.OrdinalIgnoreCase) || string.Equals(known.Code, map, StringComparison.OrdinalIgnoreCase);
}
