using System.Text.Json;

namespace Snow.Core.Battlelog;

public sealed record TopWeapon(string Name, int? Kills);

public sealed record PlayerRoundStats(string Game, BattleResult Result, int? Kills, int? Deaths, int? Score)
{
    public bool HasPlayerReport { get; init; }
    public int? KillAssists { get; init; }
    public int? ShotsFired { get; init; }
    public int? ShotsHit { get; init; }
    public double? Accuracy { get; init; }
    public int? BestStreak { get; init; }
    public int? Heals { get; init; }
    public int? Revives { get; init; }
    public int? VehiclesDestroyed { get; init; }
    public int? HeadshotRibbons { get; init; }
    public TopWeapon? TopWeapon { get; init; }

    public bool LeftEarly => Result == BattleResult.LeftEarly;

    public int HeadshotsPerRibbon => BattleReports.HeadshotsPerRibbon(Game);

    public int? HeadshotsAtLeast => HeadshotRibbons is { } n && HeadshotsPerRibbon > 0 ? n * HeadshotsPerRibbon : null;

    public double? HeadshotsPerKillAtLeast => Kills is > 0 and var k && HeadshotsAtLeast is { } h ? Math.Min(1, h / (double)k) : null;

    public double? KillDeathRatio => Kills is { } k && Deaths is { } d ? k / (double)Math.Max(1, d) : null;
}

public sealed record RoundAverages(int Games, int Counted, int Wins, int Decided, int Kills, int Deaths, long Score, int ScoredRounds,
    long ShotsFired, long ShotsHit, double? MeanAccuracy, int HeadshotsAtLeast, int KillsWithRibbons, int RoundsWithRibbons, int? BestIndex)
{
    public double? WinRate => Decided > 0 ? Wins / (double)Decided : null;
    public double? KillsPerGame => Counted > 0 ? Kills / (double)Counted : null;
    public double? DeathsPerGame => Counted > 0 ? Deaths / (double)Counted : null;
    public double? ScorePerGame => ScoredRounds > 0 ? Score / (double)ScoredRounds : null;
    public double? KillDeathRatio => Counted > 0 ? Kills / (double)Math.Max(1, Deaths) : null;
    public double? Accuracy => ShotsFired > 0 ? ShotsHit / (double)ShotsFired : MeanAccuracy;
    public double? HeadshotsPerKillAtLeast => RoundsWithRibbons > 0 && KillsWithRibbons > 0 ? Math.Min(1, HeadshotsAtLeast / (double)KillsWithRibbons) : null;

    public static RoundAverages Of(IReadOnlyList<PlayerRoundStats?> rounds)
    {
        int counted = 0, wins = 0, decided = 0, kills = 0, deaths = 0, scored = 0, headshots = 0, ribbonKills = 0, ribbonRounds = 0;
        long score = 0, fired = 0, hit = 0;
        var accuracies = new List<double>();
        int? best = null;
        for (var i = 0; i < rounds.Count; i++)
        {
            if (rounds[i] is not { Kills: { } k } r) continue;
            counted++;
            kills += k;
            deaths += r.Deaths ?? 0;
            if (r.Result != BattleResult.Unknown) decided++;
            if (r.Result == BattleResult.Won) wins++;
            if (r.Score is { } s) { score += s; scored++; }
            if (r.ShotsFired is > 0 and var f && r.ShotsHit is { } h) { fired += f; hit += h; }
            else if (r.Accuracy is { } a) accuracies.Add(a);
            if (r.HeadshotsAtLeast is { } hs) { headshots += hs; ribbonKills += k; ribbonRounds++; }
            if (best is null || k > rounds[best.Value]!.Kills) best = i;
        }
        return new RoundAverages(rounds.Count, counted, wins, decided, kills, deaths, score, scored, fired, hit,
            fired == 0 && accuracies.Count > 0 ? accuracies.Average() : null, headshots, ribbonKills, ribbonRounds, best);
    }
}

public static partial class BattleReports
{
    public static string PlayerReportPath(string game, string reportId, string personaId) =>
        $"/{game}/battlereport/loadplayerreport/{reportId}/1/{personaId}/";

    public static int HeadshotsPerRibbon(string game) => game switch { "bf3" => 5, "bf4" or "bfh" => 3, _ => 0 };

    public static string? HeadshotRibbon(string game) => game switch { "bf3" => "r11", "bf4" or "bfh" => "r04", _ => null };

    public static bool EmbedsPlayerReport(string generalJson)
    {
        using var doc = JsonDocument.Parse(generalJson);
        return ReportOf(doc.RootElement) is { } report && OwnReport(report.TryGetProperty("playerReport", out var embedded) ? embedded : default);
    }

    public static bool IsPlayerReport(string playerJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(playerJson);
            return !IsBroken(doc.RootElement) && OwnReport(doc.RootElement);
        }
        catch (JsonException) { return false; }
    }

    public static PlayerRoundStats? ParseRound(string game, string generalJson, string? playerJson, string personaId)
    {
        using var general = JsonDocument.Parse(generalJson);
        if (IsBroken(general.RootElement) || ReportOf(general.RootElement) is not { } report) return null;
        var me = PlayersOf(report).FirstOrDefault(p => Str(p, "personaId") == personaId);
        if (me.ValueKind != JsonValueKind.Object) return null;

        var kills = IntOrNull(me, "kills");
        var streak = IntOrNull(me, "killStreak");
        var round = new PlayerRoundStats(game, ResultOf(me, WinnerOf(report)), kills, IntOrNull(me, "deaths"), IntOrNull(me, "combatScore"))
        {
            KillAssists = IntOrNull(me, "killAssists"),
            Accuracy = DoubleOrNull(me, "accuracy"),
            BestStreak = streak is > 0 || kills is 0 ? streak : null,
            Heals = game == "bf3" ? null : IntOrNull(me, "heals"),
            Revives = IntOrNull(me, "revives"),
        };

        using var player = playerJson is not null && IsPlayerReport(playerJson) ? JsonDocument.Parse(playerJson) : null;
        var own = player?.RootElement ?? (report.TryGetProperty("playerReport", out var embedded) ? embedded : default);
        return OwnReport(own) ? WithPlayerReport(game, round, own) : round;
    }

    private static bool OwnReport(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object
        && (e.TryGetProperty("playerReport", out var pr) && pr.ValueKind == JsonValueKind.Object && pr.TryGetProperty("intData", out var d) && d.ValueKind == JsonValueKind.Object
            || e.TryGetProperty("stats", out var s) && s.ValueKind == JsonValueKind.Object);

    private static PlayerRoundStats WithPlayerReport(string game, PlayerRoundStats round, JsonElement own)
    {
        var ribbon = HeadshotRibbon(game);
        int? fired, hit, assists, vehicles = null, ribbons;
        TopWeapon? weapon;
        if (own.TryGetProperty("playerReport", out var pr) && pr.ValueKind == JsonValueKind.Object && pr.TryGetProperty("intData", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            fired = IntOrNull(data, "c___sfw_g");
            hit = IntOrNull(data, "c___shw_g");
            assists = IntOrNull(data, "c___ka_g");
            ribbons = ribbon is null ? null : IntOrNull(data, ribbon + "_00") ?? AwardCount(own, ribbon) ?? 0;
            weapon = WeaponOf(own.TryGetProperty("topWeapon", out var top) ? top : default);
        }
        else
        {
            var stats = own.GetProperty("stats");
            fired = IntOrNull(stats, "shots_fired");
            hit = IntOrNull(stats, "shots_hit");
            assists = IntOrNull(stats, "assists");
            vehicles = IntOrNull(stats, "vehicle_destroyed");
            ribbons = ribbon is null ? null : AwardCount(own, ribbon) ?? 0;
            weapon = own.TryGetProperty("best", out var best) && best.ValueKind == JsonValueKind.Object && best.TryGetProperty("weapon", out var w) ? WeaponOf(w) : null;
        }
        return round with
        {
            HasPlayerReport = true,
            ShotsFired = fired,
            ShotsHit = hit,
            Accuracy = fired is > 0 && hit is { } h ? h / (double)fired.Value : fired is 0 ? null : round.Accuracy,
            KillAssists = round.KillAssists ?? assists,
            VehiclesDestroyed = vehicles,
            HeadshotRibbons = ribbons,
            TopWeapon = weapon,
        };
    }

    private static int? AwardCount(JsonElement own, string ribbon)
    {
        if (!own.TryGetProperty("unlocks", out var unlocks) || unlocks.ValueKind != JsonValueKind.Object
            || !unlocks.TryGetProperty("awards", out var awards) || awards.ValueKind != JsonValueKind.Array) return null;
        var count = 0;
        foreach (var award in awards.EnumerateArray())
        {
            if (!IsRibbon(Str(award, "unlockId"), ribbon) && !IsRibbon(Str(award, "image"), ribbon)
                && Str(award, "nameSID")?.Contains("_" + ribbon + "_", StringComparison.OrdinalIgnoreCase) != true) continue;
            count += IntOrNull(award, "timesTaken") is > 0 and var taken ? taken : IntOrNull(award, "unlocked") is > 0 and var unlocked ? unlocked : 1;
        }
        return count;
    }

    private static bool IsRibbon(string? id, string ribbon) =>
        id is not null && id.StartsWith(ribbon, StringComparison.OrdinalIgnoreCase) && (id.Length == ribbon.Length || !char.IsDigit(id[ribbon.Length]));

    private static TopWeapon? WeaponOf(JsonElement w)
    {
        if (w.ValueKind != JsonValueKind.Object) return null;
        var name = Str(w, "slug") is { Length: > 0 } slug ? slug.ToUpperInvariant()
            : Str(w, "nameSID") is { Length: > 0 } sid ? sid[(sid.LastIndexOf("_WNAME_", StringComparison.Ordinal) is >= 0 and var at ? at + 7 : 0)..]
            : null;
        return name is null ? null : new TopWeapon(name, IntOrNull(w, "kills"));
    }

    private static int? IntOrNull(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.Number when v.TryGetDouble(out var d) => (int)d,
                JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) => (int)s,
                _ => null,
            }
            : null;

    private static double? DoubleOrNull(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;
}
