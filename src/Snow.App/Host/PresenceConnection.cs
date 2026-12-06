using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Core.Game;

namespace Snow.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "Only owns a SemaphoreSlim used through WaitAsync, which allocates no handle to free.")]
internal sealed class PresenceConnection
{
    private readonly SnowSession _session;
    private readonly PlayState _play;
    private readonly FriendRoster _friends;
    private readonly Func<SnowSettings> _settings;
    private readonly Notifications _notifications;
    private readonly IReporter _reporter;
    private readonly CancellationToken _stop;
    private readonly FriendPlayingWatch _playingWatch = new();
    private readonly SemaphoreSlim _switching = new(1, 1);
    private volatile PresenceClient? _client;
    private volatile PresenceMode _mode;
    private Task? _loop;
    private CancellationTokenSource? _loopStop;

    public PresenceConnection(SnowSession session, PlayState play, FriendRoster friends, Func<SnowSettings> settings, PresenceMode mode,
        Notifications notifications, IReporter reporter, CancellationToken stop)
    {
        _notifications = notifications;
        _session = session;
        _play = play;
        _friends = friends;
        _settings = settings;
        _mode = mode;
        _reporter = reporter;
        _stop = stop;
        play.Changed += change => _ = UpdateAsync();
    }

    public PresenceMode Mode => _mode;

    public void Start()
    {
        if (_mode != PresenceMode.Off) StartLoop();
    }

    public async Task SetModeAsync(PresenceMode mode)
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try
        {
            if (mode == _mode) return;
            var previous = _mode;
            _mode = mode;
            if (mode == PresenceMode.Off) { await StopLoopAsync().ConfigureAwait(false); _reporter.Info("Presence: off."); }
            else if (previous == PresenceMode.Off) StartLoop();
            else await UpdateAsync().ConfigureAwait(false);
        }
        finally { _switching.Release(); }
    }

    private void StartLoop()
    {
        _loopStop = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        var token = _loopStop.Token;
        _loop = Task.Run(() => LoopAsync(token));
    }

    public async Task StopAsync()
    {
        await _switching.WaitAsync().ConfigureAwait(false);
        try { await StopLoopAsync().ConfigureAwait(false); }
        finally { _switching.Release(); }
    }

    private async Task StopLoopAsync()
    {
        _loopStop?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        _loop = null;
        _loopStop?.Dispose();
        _loopStop = null;
    }

    public async Task UpdateAsync()
    {
        if (_client is not { } client) return;
        try { await client.SetPresenceAsync(Current(), _stop).ConfigureAwait(false); }
        catch (Exception ex) when (!_stop.IsCancellationRequested) { _reporter.Warn($"Couldn't update your status: {ex.Message}"); }
    }

    private OwnPresence Current()
    {
        if (_mode == PresenceMode.Invisible) return new OwnPresence(BasicPresence.Invisible);
        if (_play.Game is not { } game) return new OwnPresence(Basic);
        var share = _settings().ShareServer ? _play.Server : null;
        var detail = _play.GamePresence?.RichPresence is { Length: > 0 } rich ? rich
            : share?.ServerName is { Length: > 0 } serverName ? serverName
            : _play.Activity is { Length: > 0 } activity && _play.Server is null ? activity
            : null;
        return new OwnPresence(Basic, StatusName(game), game.OfferId, detail, share);
    }

    private BasicPresence Basic => _mode == PresenceMode.Away ? BasicPresence.Away : BasicPresence.Online;

    public static string StatusName(GameProfile game) => game.DisplayName.Replace("™", "").Replace("®", "").Trim();

    private async Task LoopAsync(CancellationToken stop)
    {
        var delay = TimeSpan.FromSeconds(10);
        while (!stop.IsCancellationRequested)
        {
            var lost = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var client = new PresenceClient(_session.GetAccessTokenAsync, language: () => _settings().Language);
            try
            {
                using var sal = await _session.CreateSalAsync(stop).ConfigureAwait(false) ?? throw new PresenceException("not signed in");
                var friends = await new FriendsService(sal).GetAsync(stop).ConfigureAwait(false);
                _friends.List = friends.Friends;
                if (_session.Store.GetActiveId() is { } accountId) KnownFriends.Remember(accountId, friends.Friends.Select(f => f.Pd));

                client.PresenceReceived += p =>
                {
                    if (!_friends.Presence.Update(p)) return;
                    var game = p.InGame && p.Basic != BasicPresence.Offline ? p.GameOfferId ?? p.GameName ?? p.Game : null;
                    if (_playingWatch.Started(p.Pd, game, DateTimeOffset.Now) is not null)
                    {
                        var started = string.IsNullOrEmpty(p.Game) ? "a game" : p.Game;
                        var name = _friends.List?.FirstOrDefault(f => f.Pd == p.Pd)?.DisplayName ?? "A friend";
                        var where = p.Snow?.ServerName is { Length: > 0 } server ? server : null;
                        _notifications.Show(NotificationKind.Friends, $"{name} is playing", where is null ? started : $"{started} · {where}", p.Pd);
                    }
                };
                client.Disconnected += reason => lost.TrySetResult(reason);
                client.NoticeSkipped += _reporter.Info;

                await client.ConnectAsync(Current(), stop).ConfigureAwait(false);
                _client = client;
                _playingWatch.QuietUntil = DateTimeOffset.MaxValue;
                await client.SubscribeToFriendsAsync(stop).ConfigureAwait(false);
                _playingWatch.QuietUntil = DateTimeOffset.Now.AddSeconds(20);
                _reporter.Info(_mode switch
                {
                    PresenceMode.Invisible => $"Presence: connected, you appear offline ({friends.Friends.Count} friends followed).",
                    PresenceMode.Away => $"Presence: away ({friends.Friends.Count} friends followed).",
                    _ => $"Presence: online ({friends.Friends.Count} friends followed).",
                });
                delay = TimeSpan.FromSeconds(10);

                var reason = await lost.Task.WaitAsync(stop).ConfigureAwait(false);
                _reporter.Warn($"Presence connection lost{(reason is null ? "" : $": {reason}")}; reconnecting.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { _reporter.Warn($"Presence unavailable ({ex.Message}); retrying in {delay.TotalSeconds:0} s."); }
            finally
            {
                _client = null;
                await client.DisposeAsync().ConfigureAwait(false);
            }
            try { await Task.Delay(delay, stop).ConfigureAwait(false); } catch (OperationCanceledException) { }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 300));
        }
    }
}
