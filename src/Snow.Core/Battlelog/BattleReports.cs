using System.Text.Json;

namespace Snow.Core.Battlelog;

public enum BattleResult { Unknown, Won, Lost, LeftEarly }

public sealed record BattleReportSummary(string Game, string ReportId, string PersonaId, DateTimeOffset PlayedAt,
    string Server, string Map, string Mode, BattleResult Result);

public sealed record BattleReportStats(int Kills, int Deaths, int Score, int Rank, BattleResult Result, int Players);

public sealed record ScoreboardPlayer(string PersonaId, string Name, string ClanTag, int Kills, int Deaths, int Score, int Squad, bool LeftEarly, int Rank = 0);

public sealed record ScoreboardTeam(int Id, string Name, bool Won, IReadOnlyList<ScoreboardPlayer> Players);

public sealed record BattleReportDetails(BattleReportStats? Me, IReadOnlyList<ScoreboardTeam> Teams, bool Expired)
{
    public static readonly BattleReportDetails None = new(null, [], false);

    public PlayerRoundStats? Round { get; init; }
}

public static partial class BattleReports
{
    public static readonly IReadOnlyList<string> Games = ["bf3", "bf4", "bfh"];

    public static bool StoresNoNewReports(string game) => game == "bfh";

    public static string GameName(string game) => game switch { "bf3" => "BF3", "bf4" => "BF4", "bfh" => "Hardline", _ => game };

    public static string? WebPageTitle(string answer)
    {
        var text = answer.TrimStart();
        if (!text.StartsWith('<')) return null;
        var title = TitlePattern().Match(text);
        return title.Success && System.Net.WebUtility.HtmlDecode(title.Groups[1].Value).Trim() is { Length: > 0 } name ? $"\"{name}\"" : "no title";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"<title[^>]*>([^<]*)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex TitlePattern();

    public const string Bf3LatestPath = "/bf3/battlereport/loadLatestPlayerPreviews/16/";

    public static string ListPath(string game, string personaId, DateTimeOffset before) => game switch
    {
        "bf4" => $"/bf4/warsawbattlereportspopulate/{personaId}/2048/1/",
        "bfh" => string.Create(CultureInfo.InvariantCulture, $"/bfh/warsawbattlereportspopulatemore/{personaId}/8192/1/{before.ToUnixTimeSeconds()}/"),
        _ => throw new ArgumentException($"No report list for {game}; Battlefield 3 lists only your own reports.", nameof(game)),
    };

    public static string ReportPath(string game, string reportId, string personaId) =>
        $"/{game}/battlereport/loadgeneralreport/{reportId}/1/{personaId}/";

    public static string PageUrl(string game, string reportId, string personaId) =>
        $"https://battlelog.battlefield.com/{game}/battlereport/show/1/{reportId}/{personaId}/";

    public static IReadOnlyList<BattleReportSummary> ParseWarsawList(string game, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var reports = new List<BattleReportSummary>();
        if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("gameReports", out var items) || items.ValueKind != JsonValueKind.Array)
            return reports;
        foreach (var r in items.EnumerateArray())
        {
            if (Str(r, "gameReportId") is not { } id) continue;
            var persona = r.TryGetProperty("player", out var player) ? Str(player, "personaId") ?? "" : "";
            var winner = Int(r, "winner");
            var team = Int(r, "playerTeam");
            var result = winner <= 0 || team <= 0 ? BattleResult.Unknown : winner == team ? BattleResult.Won : BattleResult.Lost;
            reports.Add(new BattleReportSummary(game, id, persona, Time(r), Tidy(Str(r, "name")), Str(r, "map") ?? "", Str(r, "gameMode") ?? "", result));
        }
        return reports;
    }

    public static IReadOnlyList<BattleReportSummary> ParseBf3Previews(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var reports = new List<BattleReportSummary>();
        if (!doc.RootElement.TryGetProperty("data", out var items) || items.ValueKind != JsonValueKind.Array) return reports;
        foreach (var r in items.EnumerateArray())
        {
            if (Str(r, "reportId") is not { } id) continue;
            var result = Int(r, "winStatus") switch { 1 => BattleResult.Won, 2 => BattleResult.Lost, 3 => BattleResult.LeftEarly, _ => BattleResult.Unknown };
            reports.Add(new BattleReportSummary("bf3", id, Str(r, "personaId") ?? "", Time(r), Tidy(Str(r, "serverName")),
                Str(r, "mapName") ?? "", Str(r, "gameMode") ?? "", result));
        }
        return reports;
    }

    public static BattleReportStats? ParseReport(string json, string personaId) => ParseDetails(json, personaId).Me;

    public static BattleReportDetails ParseDetails(string json, string personaId)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (IsBroken(root)) return BattleReportDetails.None with { Expired = true };
        if (ReportOf(root) is not { } report) return BattleReportDetails.None;
        var all = PlayersOf(report);
        var winner = WinnerOf(report);

        var teams = all.GroupBy(p => Int(p, "team")).Where(g => g.Key > 0).OrderBy(g => g.Key)
            .Select(g => new ScoreboardTeam(g.Key, TeamName(report, g.Key), g.Key == winner,
                g.Select(Player).OrderByDescending(p => p.Score).ThenByDescending(p => p.Kills).ToList()))
            .ToList();

        var me = all.FirstOrDefault(p => Str(p, "personaId") == personaId);
        if (me.ValueKind != JsonValueKind.Object) return new BattleReportDetails(null, teams, false);
        var stats = new BattleReportStats(Int(me, "kills"), Int(me, "deaths"), Int(me, "combatScore"), Int(me, "rank"), ResultOf(me, winner), all.Count);
        return new BattleReportDetails(stats, teams, false);
    }

    private static bool IsBroken(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("isBrokenBattleReport", out var broken) && broken.ValueKind == JsonValueKind.True;

    private static JsonElement? ReportOf(JsonElement root)
    {
        var report = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("gameReport", out var nested) ? nested : root;
        return report.ValueKind == JsonValueKind.Object && report.TryGetProperty("players", out _) ? report : null;
    }

    private static List<JsonElement> PlayersOf(JsonElement report)
    {
        var players = report.GetProperty("players");
        var all = players.ValueKind switch
        {
            JsonValueKind.Object => players.EnumerateObject()
                .SelectMany(p => p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray().ToList() : new List<JsonElement> { p.Value }).ToList(),
            JsonValueKind.Array => players.EnumerateArray().ToList(),
            _ => [],
        };
        return all.Where(p => p.ValueKind == JsonValueKind.Object).ToList();
    }

    private static int WinnerOf(JsonElement report) => Int(report, "winner") is > 0 and var w ? w : WinningTeam(report);

    private static BattleResult ResultOf(JsonElement me, int winner)
    {
        var team = Int(me, "team");
        return IsTrue(me, "dnf") ? BattleResult.LeftEarly
            : winner <= 0 || team <= 0 ? BattleResult.Unknown
            : winner == team ? BattleResult.Won : BattleResult.Lost;
    }

    private static ScoreboardPlayer Player(JsonElement p)
    {
        var persona = p.TryGetProperty("persona", out var x) && x.ValueKind == JsonValueKind.Object ? x : default;
        var id = Str(p, "personaId") ?? "";
        return new ScoreboardPlayer(id, Str(persona, "personaName") ?? id, Str(persona, "clanTag") ?? "",
            Int(p, "kills"), Int(p, "deaths"), Int(p, "combatScore"), Int(p, "squadId"), IsTrue(p, "dnf"), Int(p, "rank"));
    }

    private static string TeamName(JsonElement report, int team)
    {
        var key = team.ToString(CultureInfo.InvariantCulture);
        if (report.TryGetProperty("teams", out var teams) && teams.ValueKind == JsonValueKind.Object
            && teams.TryGetProperty(key, out var t) && Str(t, "name") is { Length: > 0 } name) return name;
        if (report.TryGetProperty("teamFactionMapping", out var factions) && Str(factions, key) is { Length: > 0 } faction) return faction;
        return "Team " + key;
    }

    private static bool IsTrue(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int WinningTeam(JsonElement report)
    {
        if (!report.TryGetProperty("teams", out var teams) || teams.ValueKind != JsonValueKind.Object) return 0;
        foreach (var team in teams.EnumerateObject())
            if (team.Value.ValueKind == JsonValueKind.Object && team.Value.TryGetProperty("isWinner", out var won) && won.ValueKind == JsonValueKind.True)
                return Int(team.Value, "id") is > 0 and var id ? id : int.TryParse(team.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var key) ? key : 0;
        return 0;
    }

    private static string Tidy(string? name) => string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static DateTimeOffset Time(JsonElement e) => DateTimeOffset.FromUnixTimeSeconds(Long(e, "createdAt"));

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static long Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.Number when v.TryGetDouble(out var d) => (int)d,
                JsonValueKind.String when int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
                _ => 0,
            }
            : 0;
}
