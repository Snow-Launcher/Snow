using Snow.Core.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Snow.Core.Battlelog;

namespace Snow.App;

public sealed record ArchivedReport(string AccountId, string AccountName, BattleReportSummary Report, string? RawDetails, string? RawPlayer = null);

public static class BattleReportArchive
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private static readonly Lock Gate = new();

    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "battlereports");

    private static string PathFor(BattleReportSummary r) =>
        Path.Combine(Root, Safe(r.Game), $"{Safe(r.ReportId)}-{Safe(r.PersonaId)}.json");

    public static void SaveSummary(AccountBattleReport report)
    {
        lock (Gate)
        {
            if (Read(PathFor(report.Report)) is { } known)
            {
                if (known.AccountName == report.AccountName && known.Report == report.Report) return;
                Write(known with { AccountId = report.AccountId, AccountName = report.AccountName, Report = report.Report });
                return;
            }
            Write(new ArchivedReport(report.AccountId, report.AccountName, report.Report, null));
        }
    }

    public static void SaveDetails(AccountBattleReport report, string rawJson)
    {
        lock (Gate) Write(new ArchivedReport(report.AccountId, report.AccountName, report.Report, rawJson, Read(PathFor(report.Report))?.RawPlayer));
    }

    public static void SavePlayer(AccountBattleReport report, string rawJson)
    {
        lock (Gate)
        {
            var known = Read(PathFor(report.Report));
            Write(new ArchivedReport(report.AccountId, report.AccountName, report.Report, known?.RawDetails, rawJson));
        }
    }

    public static string? Details(AccountBattleReport report)
    {
        lock (Gate) return Read(PathFor(report.Report))?.RawDetails;
    }

    public static ArchivedReport? Get(AccountBattleReport report)
    {
        lock (Gate) return Read(PathFor(report.Report));
    }

    public static IReadOnlyList<ArchivedReport> All(string? game = null)
    {
        var list = new List<ArchivedReport>();
        lock (Gate)
        {
            if (!Directory.Exists(Root)) return list;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return list; }
            foreach (var file in files)
                if (Read(file) is { } archived && (game is null || archived.Report.Game == game)) list.Add(archived);
        }
        return list;
    }

    private static void Write(ArchivedReport archived)
    {
        var path = PathFor(archived.Report);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var node = new JsonObject
            {
                ["accountId"] = archived.AccountId,
                ["accountName"] = archived.AccountName,
                ["report"] = JsonSerializer.SerializeToNode(archived.Report, Json),
                ["details"] = archived.RawDetails is null ? null : JsonNode.Parse(archived.RawDetails),
                ["player"] = archived.RawPlayer is null ? null : JsonNode.Parse(archived.RawPlayer),
            };
            AtomicFile.WriteAllText(path, node.ToJsonString(Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    private static ArchivedReport? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var node = JsonNode.Parse(File.ReadAllText(path));
            if (node?["report"]?.Deserialize<BattleReportSummary>(Json) is not { } summary) return null;
            return new ArchivedReport(node["accountId"]?.GetValue<string>() ?? "", node["accountName"]?.GetValue<string>() ?? "",
                summary, node["details"] is { } details ? details.ToJsonString() : null, node["player"] is { } player ? player.ToJsonString() : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static string FetchedPath => Path.Combine(Root, "fetched-once.txt");

    public static bool WasFetched(string accountId, string game)
    {
        lock (Gate)
        {
            try { return File.Exists(FetchedPath) && File.ReadAllLines(FetchedPath).Contains($"{game} {accountId}"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public static void MarkFetched(string accountId, string game)
    {
        lock (Gate)
        {
            try
            {
                var lines = File.Exists(FetchedPath) ? File.ReadAllLines(FetchedPath).ToList() : [];
                if (lines.Contains($"{game} {accountId}")) return;
                Directory.CreateDirectory(Root);
                AtomicFile.WriteAllLines(FetchedPath, lines.Append($"{game} {accountId}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string Safe(string part) => string.Concat(part.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
}
