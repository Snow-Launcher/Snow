using Snow.App;
using Snow.Core.Battlelog;

namespace Snow.Gui.Services;

public sealed class BattleReportCache(BattleReportService service, GuiReporter reporter)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, Task<BattleReportDetails>> _details = new();
    private readonly object _lock = new();
    private Task<IReadOnlyList<AccountBattleReport>>? _list;
    private DateTime _listedAt;

    public Task<IReadOnlyList<AccountBattleReport>> ListAsync(bool refresh = false)
    {
        lock (_lock)
        {
            if (refresh || _list is null || _list.IsFaulted || DateTime.UtcNow - _listedAt > Fresh)
            {
                _listedAt = DateTime.UtcNow;
                _list = Task.Run(() => service.ListAsync(null, reporter.Background));
            }
            return _list;
        }
    }

    public bool HasList
    {
        get { lock (_lock) return _list is { IsCompletedSuccessfully: true }; }
    }

    public static Task<IReadOnlyList<AccountBattleReport>> SavedAsync() => Task.Run(() => BattleReportService.Saved());

    public Task<BattleReportDetails> DetailsAsync(AccountBattleReport report)
    {
        var key = report.Report.Game + "/" + report.Report.ReportId + "/" + report.Report.PersonaId;
        lock (_lock)
        {
            if (_details.TryGetValue(key, out var known) && !known.IsFaulted) return known;
            var task = Task.Run(() => service.DetailsAsync(report));
            _details[key] = task;
            return task;
        }
    }
}
