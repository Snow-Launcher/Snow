using Snow.Core.Battlelog;

namespace Snow.Cli;

internal sealed class ReportCommands(BattleReportService reports)
{
    private const int StatsFor = 10;

    internal async Task<int> ReportsAsync(string[] args)
    {
        var game = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))?.ToLowerInvariant();
        if (game is not null && !BattleReports.Games.Contains(game)) { Console.Error.WriteLine("Battle reports are for bf3, bf4 and bfh."); return 2; }
        var withStats = args.Contains("--stats");
        using var cts = new CancellationTokenSource();
        using var stop = CliSupport.StopOnSignals(cts);

        var list = await reports.ListAsync(game, ConsoleReporter.Instance, cts.Token);
        if (list.Count == 0) { Console.WriteLine("No battle reports."); return 0; }
        var accounts = list.Select(r => r.AccountId).Distinct().Count();
        foreach (var (report, i) in list.Select((r, i) => (r, i)))
        {
            var r = report.Report;
            var line = $"{r.PlayedAt.ToLocalTime():yyyy-MM-dd HH:mm}  {r.Game,-3}  {Result(r.Result),-10} {report.ModeLabel,-18} {report.MapLabel,-24} {r.Server}";
            if (accounts > 1) line += $"  ({report.AccountName})";
            Console.WriteLine(line);
            if (withStats && i < StatsFor)
            {
                try
                {
                    var details = await reports.DetailsAsync(report, cts.Token);
                    Console.WriteLine(details.Round is { } round ? "                         " + RoundLine(round)
                        : details.Me is { } s ? string.Create(CultureInfo.InvariantCulture, $"                         {s.Kills} K  {s.Deaths} D  {s.Score:N0} points, rank {s.Rank}, {s.Players} players: {Result(s.Result)}")
                        : "                         (Battlelog has no details for this one)");
                }
                catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
                {
                    Console.WriteLine($"                         (details unavailable: {ex.Message})");
                }
            }
        }
        if (withStats)
        {
            var averages = RoundAverages.Of(list.Select(BattleReportService.ArchivedRound).ToList());
            if (averages.Counted > 0) Console.WriteLine(AveragesLine(averages));
        }
        if (!withStats) Console.WriteLine($"Kills, deaths, accuracy and headshots for the newest {StatsFor}, with averages: snow reports{(game is null ? "" : " " + game)} --stats");
        return 0;
    }

    private static string RoundLine(PlayerRoundStats r)
    {
        var parts = new List<string> { $"{Num(r.Kills)} K", $"{Num(r.Deaths)} D", $"K/D {Ratio(r.KillDeathRatio)}", $"acc {Pct(r.Accuracy)}" };
        if (r.HeadshotsAtLeast is { } hs) parts.Add($"HS≈ ≥{hs}" + (r.HeadshotsPerKillAtLeast is { } share ? $" (≥{share:0%} of kills)" : ""));
        if (r.KillAssists is { } assists) parts.Add($"{assists} assists");
        if (r.BestStreak is > 0 and var streak) parts.Add($"best streak {streak}");
        if (r.Score is { } score) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{score:N0} points"));
        if (r.TopWeapon is { } weapon) parts.Add($"top {weapon.Name}" + (weapon.Kills is { } k ? $" ({k})" : ""));
        return string.Join("  ", parts) + ": " + Result(r.Result);
    }

    private static string AveragesLine(RoundAverages a)
    {
        var from = a.Counted == a.Games ? $"{a.Games} rounds" : $"{a.Counted} of {a.Games} rounds";
        var line = string.Create(CultureInfo.InvariantCulture, $"Averages over {from}: {a.KillsPerGame:0.0} kills, {a.DeathsPerGame:0.0} deaths, K/D {Ratio(a.KillDeathRatio)}, accuracy {Pct(a.Accuracy)}");
        if (a.HeadshotsPerKillAtLeast is { } share) line += string.Create(CultureInfo.InvariantCulture, $", HS/K ≥{share:0%} (from headshot ribbons)");
        if (a.ScorePerGame is { } score) line += string.Create(CultureInfo.InvariantCulture, $", {score:N0} points");
        if (a.WinRate is { } won) line += $", won {won:0%}";
        return line;
    }

    private static string Num(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "–";

    private static string Ratio(double? value) => value?.ToString("0.00", CultureInfo.InvariantCulture) ?? "–";

    private static string Pct(double? value) => value is { } v ? (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "–";

    private static string Result(BattleResult result) => result switch
    {
        BattleResult.Won => "won",
        BattleResult.Lost => "lost",
        BattleResult.LeftEarly => "left early",
        _ => "–",
    };
}
