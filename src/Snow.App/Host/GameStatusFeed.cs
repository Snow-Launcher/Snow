using System.Collections.Concurrent;
using Snow.Core.Game;

namespace Snow.App;

internal sealed class GameStatusFeed
{
    private static readonly TimeSpan SwitchShowsWithin = TimeSpan.FromSeconds(15);

    private readonly PlayState _play;
    private readonly Notifications _notifications;
    private readonly IReporter _reporter;
    private readonly CancellationToken _stop;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _watching = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, GameStatus> _latest = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, GameStatus> _lastError = new(StringComparer.OrdinalIgnoreCase);

    public GameStatusFeed(PlayState play, Notifications notifications, IReporter reporter, CancellationToken stop)
    {
        _play = play;
        _notifications = notifications;
        _reporter = reporter;
        _stop = stop;
        play.Changed += _ => Follow();
    }

    public GameStatus? Latest(string gameId) => _latest.GetValueOrDefault(gameId);

    public GameStatus? LastError(string gameId) => _lastError.GetValueOrDefault(gameId);

    private void Follow()
    {
        foreach (var session in _play.Sessions)
        {
            var game = session.Game;
            if (string.IsNullOrEmpty(game.PipeName) || string.IsNullOrEmpty(game.ProcessName)) continue;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            if (!_watching.TryAdd(game.Id, cts)) { cts.Dispose(); continue; }
            _ = WatchAsync(game, cts);
        }
    }

    private async Task TellRemovedAsync(GameProfile game, GameStatus status, DateTimeOffset connectingSince)
    {
        var server = _play.Sessions.FirstOrDefault(s => s.Game.Id == game.Id)?.Server?.ServerName;
        if (!status.IsRemoval)
        {
            await Task.Delay(SwitchShowsWithin, _stop).ConfigureAwait(false);
            if (_play.StartedSince(game.Id, connectingSince)) return;
        }
        _notifications.Show(NotificationKind.Kicks, $"{(status.IsRemoval ? "Removed" : "Disconnected")} from {(string.IsNullOrEmpty(server) ? game.DisplayName : server)}", status.Error!, game.Id);
    }

    private async Task WatchAsync(GameProfile game, CancellationTokenSource cts)
    {
        try
        {
            var removal = new RemovalWatch();
            var join = new JoinWatch();
            string? where = null;
            var watcher = new GameWatcher(game.PipeName, game.ProcessName, game.DisplayName, StatePipeRelay.For(game.Id, _reporter));
            watcher.Event += e =>
            {
                if (e.Kind == "pipe" && e.Detail.StartsWith("connected", StringComparison.Ordinal)) _reporter.Info($"{game.DisplayName}: {e.Detail}.");
                if (e.Kind != "state" || GameStatus.Parse(e.Detail, e.At) is not { } status) return;
                _latest[game.Id] = status;
                if (status.Error is not null) _lastError[game.Id] = status;
                join.Saw(status);
                where ??= _play.Sessions.FirstOrDefault(s => s.Game.Id == game.Id)?.Server is { } sp ? sp.ServerName ?? sp.Server : null;
                _reporter.Info($"{game.DisplayName}: {status.State ?? $"{status.ErrorCode} ({status.Error})"}");
                if (removal.NeedsNotice(status, joinCardShows: !_play.IsFromBattlelog(game.Id)))
                {
                    var since = removal.ConnectingSince;
                    _ = Task.Run(() => TellRemovedAsync(game, status, since), CancellationToken.None);
                }
            };
            await watcher.RunAsync(cts.Token).ConfigureAwait(false);
            if (join.Summary(where ?? game.DisplayName) is { } outcome) _reporter.Info(outcome);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException) { }
        finally
        {
            _watching.TryRemove(new KeyValuePair<string, CancellationTokenSource>(game.Id, cts));
            cts.Dispose();
        }
    }
}
