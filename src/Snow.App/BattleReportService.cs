using Snow.Content.Servers;
using Snow.Core.Battlelog;
using Snow.Core.Game;

namespace Snow.App;

public sealed record AccountBattleReport(string AccountId, string AccountName, BattleReportSummary Report)
{
    public string MapLabel => MapNames.Of(Report.Game, Report.Map) ?? Report.Map;

    public string ModeLabel => BattlelogServerList.ModeLabel(Report.Mode) ?? Report.Mode;

    public string PageUrl => BattleReports.PageUrl(Report.Game, Report.ReportId, Report.PersonaId);
}

public sealed class BattleReportService(SnowSession session) : IDisposable
{
    private static readonly TimeSpan SessionLife = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, (Task<BattlelogSession> Session, DateTime Since)> _sessions = new();
    private readonly object _lock = new();

    public static IReadOnlyList<AccountBattleReport> Saved(string? game = null) =>
        BattleReportArchive.All(game).Select(a => new AccountBattleReport(a.AccountId, a.AccountName, a.Report))
            .OrderByDescending(r => r.Report.PlayedAt).ToList();

    private static readonly TimeSpan ListLimit = TimeSpan.FromSeconds(45);

    public async Task<IReadOnlyList<AccountBattleReport>> ListAsync(string? game, IReporter reporter, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ListLimit);
        try { return await ListOnlineAsync(game, reporter, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn("Battlelog didn't answer in time; showing the battle reports Snow has saved.");
            return Saved(game);
        }
    }

    private async Task<IReadOnlyList<AccountBattleReport>> ListOnlineAsync(string? game, IReporter reporter, CancellationToken cancellationToken)
    {
        var games = game is null ? BattleReports.Games : BattleReports.Games.Where(g => g == game).ToList();
        var all = new List<AccountBattleReport>();
        var played = BattleReportArchive.All().Select(a => (a.AccountId, a.Report.Game)).ToHashSet();
        foreach (var summary in await session.Store.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!summary.TokenValid && !summary.Renewable) continue;
            var name = summary.DisplayName ?? summary.Id;
            try
            {
                if (await session.Store.LoadAsync(summary.Id, cancellationToken).ConfigureAwait(false) is not { PersonaId: { Length: > 0 } persona }) continue;
                if (await session.GetAccessTokenForAsync(summary.Id, cancellationToken).ConfigureAwait(false) is null)
                {
                    reporter.Warn($"{name}: signed out; sign in again to see its battle reports.");
                    continue;
                }
                foreach (var g in games)
                {
                    var once = BattleReports.StoresNoNewReports(g);
                    if (once && game is null && BattleReportArchive.WasFetched(summary.Id, g)) continue;
                    try
                    {
                        var path = g == "bf3" ? BattleReports.Bf3LatestPath : BattleReports.ListPath(g, persona, DateTimeOffset.UtcNow);
                        var json = await GetAsync(summary.Id, path, cancellationToken).ConfigureAwait(false);
                        if (BattleReports.WebPageTitle(json) is { } page)
                        {
                            if (played.Contains((summary.Id, g)))
                                reporter.Warn($"{name}: Battlelog sent a web page ({page}) instead of the {BattleReports.GameName(g)} battle reports; try again later.");
                            else
                            {
                                if (once) BattleReportArchive.MarkFetched(summary.Id, g);
                                if (game is not null) reporter.Info($"{name}: Battlelog has no {BattleReports.GameName(g)} battle reports for this account.");
                            }
                            continue;
                        }
                        var reports = g == "bf3" ? BattleReports.ParseBf3Previews(json) : BattleReports.ParseWarsawList(g, json);
                        if (once) BattleReportArchive.MarkFetched(summary.Id, g);
                        all.AddRange(reports.Select(r => new AccountBattleReport(summary.Id, name, r with { PersonaId = r.PersonaId.Length > 0 ? r.PersonaId : persona })));
                    }
                    catch (System.Text.Json.JsonException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        reporter.Warn($"{name}: Battlelog's {BattleReports.GameName(g)} battle reports couldn't be read ({ex.Message}).");
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException or IOException
                                               or Snow.Content.Library.SalGraphQlException
                                           && !cancellationToken.IsCancellationRequested)
            {
                reporter.Warn($"{name}: Battlelog's battle reports couldn't be read ({ex.Message}).");
            }
        }
        foreach (var listed in all) BattleReportArchive.SaveSummary(listed);
        var seen = all.Select(Key).ToHashSet(StringComparer.Ordinal);
        foreach (var archived in BattleReportArchive.All(game))
            if (seen.Add(Key(new AccountBattleReport(archived.AccountId, archived.AccountName, archived.Report))))
                all.Add(new AccountBattleReport(archived.AccountId, archived.AccountName, archived.Report));
        _ = ArchiveMissingAsync(all);
        return all.OrderByDescending(r => r.Report.PlayedAt).ToList();
    }

    private static string Key(AccountBattleReport r) => $"{r.Report.Game}/{r.Report.ReportId}/{r.Report.PersonaId}";

    private int _archiving;

    private async Task ArchiveMissingAsync(IReadOnlyList<AccountBattleReport> reports)
    {
        if (Interlocked.Exchange(ref _archiving, 1) == 1) return;
        try
        {
            foreach (var report in reports.ToList())
            {
                var archived = BattleReportArchive.Get(report);
                var general = archived?.RawDetails;
                if (general is null)
                {
                    general = await PacedAsync(async () => await FetchGeneralAsync(report, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
                    if (general is null || BattleReportArchive.Details(report) is null) continue;
                }
                if (NeedsPlayer(report, general, archived?.RawPlayer))
                    await PacedAsync(() => FetchPlayerAsync(report, CancellationToken.None)).ConfigureAwait(false);
            }
        }
        finally { Volatile.Write(ref _archiving, 0); }
    }

    private static async Task<string?> PacedAsync(Func<Task<string?>> fetch)
    {
        try { return await fetch().ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException or IOException) { return null; }
        finally { await Task.Delay(ArchivePause).ConfigureAwait(false); }
    }

    private static readonly TimeSpan ArchivePause = TimeSpan.FromSeconds(1);

    private readonly HashSet<string> _playerTried = new(StringComparer.Ordinal);

    public async Task<BattleReportStats?> StatsAsync(AccountBattleReport report, CancellationToken cancellationToken = default) =>
        (await DetailsAsync(report, cancellationToken).ConfigureAwait(false)).Me;

    public async Task<BattleReportDetails> DetailsAsync(AccountBattleReport report, CancellationToken cancellationToken = default)
    {
        var archived = BattleReportArchive.Get(report);
        var general = archived?.RawDetails ?? await FetchGeneralAsync(report, cancellationToken).ConfigureAwait(false);
        var details = BattleReports.ParseDetails(general, report.Report.PersonaId);
        if (details.Me is null) return details;
        var player = archived?.RawPlayer;
        if (NeedsPlayer(report, general, player))
        {
            try { player = await FetchPlayerAsync(report, cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException or IOException
                                       && !cancellationToken.IsCancellationRequested) { }
        }
        return details with { Round = BattleReports.ParseRound(report.Report.Game, general, player, report.Report.PersonaId) };
    }

    public static PlayerRoundStats? ArchivedRound(AccountBattleReport report)
    {
        if (BattleReportArchive.Get(report) is not { RawDetails: { } general } archived) return null;
        try { return BattleReports.ParseRound(report.Report.Game, general, archived.RawPlayer, report.Report.PersonaId); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    private async Task<string> FetchGeneralAsync(AccountBattleReport report, CancellationToken cancellationToken)
    {
        var json = await GetAsync(report.AccountId, BattleReports.ReportPath(report.Report.Game, report.Report.ReportId, report.Report.PersonaId), cancellationToken)
            .ConfigureAwait(false);
        var details = BattleReports.ParseDetails(json, report.Report.PersonaId);
        if (!details.Expired && details.Teams.Count > 0) BattleReportArchive.SaveDetails(report, json);
        return json;
    }

    private async Task<string?> FetchPlayerAsync(AccountBattleReport report, CancellationToken cancellationToken)
    {
        lock (_lock) _playerTried.Add(Key(report));
        var json = await GetAsync(report.AccountId, BattleReports.PlayerReportPath(report.Report.Game, report.Report.ReportId, report.Report.PersonaId), cancellationToken)
            .ConfigureAwait(false);
        if (!BattleReports.IsPlayerReport(json)) return null;
        BattleReportArchive.SavePlayer(report, json);
        return json;
    }

    private bool NeedsPlayer(AccountBattleReport report, string general, string? player)
    {
        if (player is not null) return false;
        lock (_lock) if (_playerTried.Contains(Key(report))) return false;
        try { return BattleReports.ParseDetails(general, report.Report.PersonaId).Me is not null && !BattleReports.EmbedsPlayerReport(general); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    private async Task<string> GetAsync(string accountId, string path, CancellationToken cancellationToken)
    {
        var (battlelog, reused) = SessionFor(accountId, fresh: false, cancellationToken);
        try
        {
            var answer = await (await battlelog.ConfigureAwait(false)).GetXhrAsync(path, cancellationToken).ConfigureAwait(false);
            if (!reused || BattleReports.WebPageTitle(answer) is null) return answer;
            (battlelog, _) = SessionFor(accountId, fresh: true, cancellationToken);
            return await (await battlelog.ConfigureAwait(false)).GetXhrAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (reused && ex is HttpRequestException or InvalidOperationException or ObjectDisposedException && !cancellationToken.IsCancellationRequested)
        {
            (battlelog, _) = SessionFor(accountId, fresh: true, cancellationToken);
            return await (await battlelog.ConfigureAwait(false)).GetXhrAsync(path, cancellationToken).ConfigureAwait(false);
        }
    }

    private (Task<BattlelogSession> Session, bool Reused) SessionFor(string accountId, bool fresh, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!fresh && _sessions.TryGetValue(accountId, out var known) && !known.Session.IsFaulted && !known.Session.IsCanceled
                && DateTime.UtcNow - known.Since < SessionLife)
                return (known.Session, known.Session.IsCompletedSuccessfully);
            if (_sessions.TryGetValue(accountId, out var old)) _ = old.Session.ContinueWith(t => t.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
            var created = CreateAsync(accountId, cancellationToken);
            _sessions[accountId] = (created, DateTime.UtcNow);
            return (created, false);
        }
    }

    private async Task<BattlelogSession> CreateAsync(string accountId, CancellationToken cancellationToken)
    {
        var token = await session.GetAccessTokenForAsync(accountId, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("This account is signed out; sign in again to see its battle reports.");
        return await BattlelogSession.CreateAsync(token, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var (created, _) in _sessions.Values)
                if (created.IsCompletedSuccessfully) created.Result.Dispose();
            _sessions.Clear();
        }
    }
}
