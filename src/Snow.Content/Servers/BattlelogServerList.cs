using System.Text.Json;
using Snow.Core.Battlelog;

namespace Snow.Content.Servers;

public sealed record BattlelogListedServer(
    string Guid, string Name, string Ip, int Port, int Players, int MaxPlayers, int Queue, int Spectators,
    string? Map, string? ModeCode, bool Password, bool Ranked, bool PunkBuster, int RegionCode, string? Country)
{
    public int SpectatorSlots { get; init; }

    public int QueueSlots { get; init; }

    public int TickRate { get; init; }

    public bool FairFight { get; init; }

    public int Preset { get; init; }

    public (int Current, int Max) Commanders { get; init; }
}

public static class BattlelogServerList
{
    private const int PageSize = 60;
    private const int MaxPages = 10;

    public static async Task<IReadOnlyList<BattlelogListedServer>> ListAsync(BattlelogSession battlelog, string game, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, BattlelogListedServer>(StringComparer.OrdinalIgnoreCase);
        if (game == "bf3")
        {
            foreach (var s in Parse(await battlelog.GetAjaxAsync("/bf3/servers/pc/", cancellationToken).ConfigureAwait(false)))
                found[s.Guid] = s;
            return found.Values.ToList();
        }

        return await ReadPagesAsync(offset => battlelog.GetXhrAsync($"/{game}/servers/getServers/pc/?offset={offset}&count={PageSize}", cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    public static async Task<IReadOnlyList<BattlelogListedServer>> ReadPagesAsync(Func<int, Task<string>> fetchOffset, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, BattlelogListedServer>(StringComparer.OrdinalIgnoreCase);
        const int Parallel = 4;
        for (var first = 0; first < MaxPages; first += Parallel)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pages = await Task.WhenAll(Enumerable.Range(first, Math.Min(Parallel, MaxPages - first))
                .Select(page => ReadPageAsync(fetchOffset, page * PageSize))).ConfigureAwait(false);
            var before = found.Count;
            foreach (var s in pages.SelectMany(p => p ?? [])) found[s.Guid] = s;
            if (pages.Any(p => p is { Count: < PageSize }) || found.Count == before) break;
        }
        return found.Values.ToList();
    }

    private static async Task<IReadOnlyList<BattlelogListedServer>?> ReadPageAsync(Func<int, Task<string>> fetchOffset, int offset) =>
        TryParse(await fetchOffset(offset).ConfigureAwait(false)) ?? TryParse(await fetchOffset(offset).ConfigureAwait(false));

    public static IReadOnlyList<BattlelogListedServer> Parse(string json) => TryParse(json) ?? [];

    public static IReadOnlyList<BattlelogListedServer>? TryParse(string json)
    {
        var list = new List<BattlelogListedServer>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            JsonElement array = default;
            var ok = (root.TryGetProperty("data", out array) && array.ValueKind == JsonValueKind.Array)
                     || (root.TryGetProperty("context", out var c) && c.ValueKind == JsonValueKind.Object && c.TryGetProperty("servers", out array) && array.ValueKind == JsonValueKind.Array && array.GetArrayLength() > 0)
                     || (root.TryGetProperty("globalContext", out var g) && g.ValueKind == JsonValueKind.Object && g.TryGetProperty("servers", out array) && array.ValueKind == JsonValueKind.Array);
            if (!ok) return null;
            foreach (var s in array.EnumerateArray())
                if (ParseServer(s) is { } server) list.Add(server);
        }
        return list;
    }

    public static BattlelogListedServer? ParseServer(JsonElement s)
    {
        if (s.ValueKind != JsonValueKind.Object || Str(s, "guid") is not { Length: > 0 } guid) return null;
        (int Current, int Max) Slot(string type) =>
            s.TryGetProperty("slots", out var slots) && slots.ValueKind == JsonValueKind.Object &&
            slots.TryGetProperty(type, out var slot) && slot.ValueKind == JsonValueKind.Object
                ? (Int(slot, "current"), Int(slot, "max"))
                : (0, 0);
        var soldiers = Slot("2");
        var commanders = Slot("4");
        return new BattlelogListedServer(guid, Str(s, "name") ?? "", Str(s, "ip") ?? "", Int(s, "port"),
            soldiers.Current, soldiers.Max, Slot("1").Current, Slot("8").Current,
            Str(s, "map"), Str(s, "mapMode"), Int(s, "hasPassword") != 0, Int(s, "ranked") != 0, Int(s, "punkbuster") != 0,
            Int(s, "region"), Str(s, "country")?.ToUpperInvariant())
        {
            SpectatorSlots = Slot("8").Max, QueueSlots = Slot("1").Max, TickRate = Int(s, "tickRate"), FairFight = Int(s, "fairfight") != 0,
            Preset = Int(s, "preset"), Commanders = commanders,
        };
    }

    public static string? RegionName(int code) => code switch
    {
        1 => "NAm",
        2 => "SAm",
        8 => "Afr",
        16 => "EU",
        32 => "Asia",
        64 => "OC",
        _ => null,
    };

    private static readonly Dictionary<long, string> ModeLabels = new()
    {
        [1] = "Conquest Small", [2] = "Rush", [4] = "Squad Rush", [8] = "Squad Deathmatch", [16] = "Onslaught", [32] = "Team Deathmatch",
        [64] = "Conquest Large", [128] = "Conquest Assault Large", [256] = "Conquest Assault", [512] = "Gun Master", [1024] = "Conquest Domination",
        [2048] = "TDM Close Quarters", [8192] = "Combat Mission", [131072] = "Tank Superiority", [262144] = "Objective Raid",
        [524288] = "Capture the Flag", [1048576] = "Bomb Squad", [2097152] = "Obliteration", [4194304] = "Scavenger", [8388608] = "Air Superiority",
        [33554432] = "Carrier Assault", [67108864] = "Carrier Assault Large", [134217728] = "Carrier Assault Small",
        [268435456] = "Blood Money", [536870912] = "Conquest Small", [1073741824] = "Conquest Large", [2147483648] = "Heist",
        [4294967296] = "Hotwire", [8589934592] = "Crosshair", [17179869184] = "Rescue", [34359738368] = "Chain Link",
        [137438953472] = "Squad Obliteration", [274877906944] = "Bounty Hunter", [549755813888] = "Squad Heist",
    };

    public static string? ModeLabel(string? code) =>
        long.TryParse(code, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var bits)
            ? ModeLabels.GetValueOrDefault(bits) : null;

    public static string? Bf4ModeName(string? code) => code switch
    {
        "1" => "ConquestSmall",
        "2" => "RushLarge",
        "8" => "SquadDeathMatch",
        "32" => "TeamDeathMatch",
        "64" => "ConquestLarge",
        "512" => "GunMaster",
        "1024" => "Domination",
        "524288" => "CaptureTheFlag",
        "2097152" => "Obliteration",
        "8388608" => "AirSuperiority",
        "16777216" => "Elimination",
        "67108864" => "CarrierAssaultLarge",
        "134217728" => "CarrierAssaultSmall",
        "34359738368" => "Chainlink",
        "137438953472" => "SquadObliteration",
        _ => null,
    };

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static int Int(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetInt32(out var n) ? n : 0,
            JsonValueKind.String => int.TryParse(v.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0,
            JsonValueKind.True => 1,
            _ => 0,
        };
    }
}
