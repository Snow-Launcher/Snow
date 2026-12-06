using Snow.Content.Servers;
using Snow.Core.Battlelog;

namespace Snow.App;

internal sealed class ActiveGameWatcher(SnowSession session, PlayState play, IReporter reporter, bool verbose, CancellationToken stop)
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(45);

    private readonly Dictionary<string, (int Score, int Kills, int Deaths)> _last = new();
    private readonly Dictionary<string, DateTime> _moved = new();
    private string? _soldier;

    public async Task RunAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(Every, stop).ConfigureAwait(false);
                var sessions = play.Sessions;
                if (sessions.Count < 2) { _last.Clear(); _moved.Clear(); continue; }
                try { await CheckAsync(sessions).ConfigureAwait(false); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException or InvalidOperationException) { }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckAsync(IReadOnlyList<PlaySession> sessions)
    {
        if (sessions.Any(r => Code(r.Game.Id) is null)) return;
        _soldier ??= await SoldierAsync().ConfigureAwait(false);
        if (_soldier is null) return;
        var bflist = new BflistClient();
        var lines = new Dictionary<string, (int, int, int)>();
        foreach (var running in sessions)
        {
            var server = await bflist.FindPlayerServerAsync(Code(running.Game.Id)!.Value, _soldier, stop).ConfigureAwait(false);
            var me = server?.Players.FirstOrDefault(p => string.Equals(p.Name, _soldier, StringComparison.OrdinalIgnoreCase));
            if (me is null) return;
            lines[running.Game.Id] = (me.Score, me.Kills, me.Deaths);
        }
        var now = DateTime.UtcNow;
        foreach (var (game, line) in lines)
        {
            if (_last.TryGetValue(game, out var before) && before != line) _moved[game] = now;
            _last[game] = line;
        }
        if (_moved.Where(m => lines.ContainsKey(m.Key)).OrderByDescending(m => m.Value).FirstOrDefault() is { Key: { } active } &&
            play.Activate(active) && verbose)
            reporter.Info($"Playing {active} now (its score moved).");
    }

    private async Task<string?> SoldierAsync()
    {
        var token = await session.GetAccessTokenAsync(stop).ConfigureAwait(false);
        return token is null ? null : (await BattlelogSession.GetPersonaAsync(token, stop).ConfigureAwait(false)).PersonaName;
    }

    private static BfGame? Code(string gameId) => gameId switch { "bf3" => BfGame.Bf3, "bf4" => BfGame.Bf4, "bfh" => BfGame.Bfh, _ => null };
}
