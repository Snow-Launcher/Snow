using Snow.Core.Battlelog;

namespace Snow.App;

internal sealed class BattlelogPresenceLink : IAsyncDisposable
{
    private static readonly string[] WebChannel = ["web"];
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(2);

    private readonly SnowSession _session;
    private readonly string _section;
    private readonly IReporter _reporter;
    private readonly CancellationToken _stop;
    private readonly SemaphoreSlim _changing = new(1, 1);
    private PresenceMode _mode = PresenceMode.Off;
    private CancellationTokenSource? _workStop;
    private Task? _work;

    public BattlelogPresenceLink(SnowSession session, string section, IReporter reporter, CancellationToken stop)
    {
        _session = session;
        _section = section;
        _reporter = reporter;
        _stop = stop;
    }

    public async Task SetModeAsync(PresenceMode mode)
    {
        await _changing.WaitAsync(_stop).ConfigureAwait(false);
        try
        {
            var wasShown = Shown(_mode);
            if (mode == _mode || Shown(mode) && wasShown) { _mode = mode; return; }
            _mode = mode;
            await StopWorkAsync().ConfigureAwait(false);
            if (mode == PresenceMode.Off) return;
            _workStop = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            var token = _workStop.Token;
            _work = Task.Run(() => Shown(mode) ? StayOnlineAsync(token) : AppearOfflineAsync(token), CancellationToken.None);
        }
        finally { _changing.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _changing.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try { await StopWorkAsync().ConfigureAwait(false); }
        finally { _changing.Release(); }
        _changing.Dispose();
    }

    private static bool Shown(PresenceMode mode) => mode is PresenceMode.Online or PresenceMode.Away;

    private async Task StopWorkAsync()
    {
        if (_workStop is null) return;
        await _workStop.CancelAsync().ConfigureAwait(false);
        if (_work is not null) { try { await _work.ConfigureAwait(false); } catch (OperationCanceledException) { } }
        _workStop.Dispose();
        _workStop = null;
        _work = null;
    }

    private async Task StayOnlineAsync(CancellationToken stop)
    {
        var delay = TimeSpan.FromSeconds(15);
        var visibleChecked = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var token = await _session.GetAccessTokenAsync(stop).ConfigureAwait(false) ?? throw new InvalidOperationException("not signed in");
                using var battlelog = await BattlelogSession.CreateAsync(token, stop).ConfigureAwait(false);
                if (!visibleChecked)
                {
                    if (!(await BattlelogVisibility.ReadAsync(battlelog, _section, stop).ConfigureAwait(false)).Visible)
                    {
                        await BattlelogVisibility.TurnVisibleAsync(battlelog, _section, stop).ConfigureAwait(false);
                        _reporter.Info("Battlelog: presence turned back on.");
                    }
                    visibleChecked = true;
                }
                var page = await battlelog.GetAjaxAsync($"/{_section}/", stop).ConfigureAwait(false);
                var credentials = BeaconPush.ReadCredentials(page) ?? throw new InvalidOperationException("Battlelog gave no push connection");
                await using var push = new BeaconPush();
                await push.ConnectAsync(credentials, WebChannel, stop).ConfigureAwait(false);
                var marked = await BattlelogVisibility.MarkActiveAsync(battlelog, _section, stop).ConfigureAwait(false);
                _reporter.Info("Battlelog: online.");
                delay = TimeSpan.FromSeconds(15);

                try
                {
                    while (true)
                    {
                        var tick = Task.Delay(CheckEvery, stop);
                        if (await Task.WhenAny(push.Closed, tick).ConfigureAwait(false) == push.Closed) break;
                        await tick.ConfigureAwait(false);
                        if (_mode == PresenceMode.Online || !marked) marked = await BattlelogVisibility.MarkActiveAsync(battlelog, _section, stop).ConfigureAwait(false) || marked;
                        else await BattlelogVisibility.IsIdleAsync(battlelog, _section, stop).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    await SignOutAsync(battlelog).ConfigureAwait(false);
                    throw;
                }
                var reason = await push.Closed.ConfigureAwait(false);
                _reporter.Warn($"Battlelog connection lost{(string.IsNullOrEmpty(reason) ? "" : $" ({reason})")}; reconnecting.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _reporter.Warn($"Battlelog presence unavailable ({ex.GetType().Name}: {ex.Message}); retrying in {delay.TotalSeconds:0} s.");
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 300));
            }
            try { await Task.Delay(delay, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task SignOutAsync(BattlelogSession battlelog)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await BattlelogVisibility.SignOutAsync(battlelog, _section, timeout.Token).ConfigureAwait(false);
            _reporter.Info("Battlelog: signed out, you show offline.");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _reporter.Warn($"Couldn't sign out of Battlelog ({ex.Message}); it may show you online for a while.");
        }
    }

    private async Task AppearOfflineAsync(CancellationToken stop)
    {
        var delay = TimeSpan.FromSeconds(15);
        for (var attempt = 0; attempt < 5 && !stop.IsCancellationRequested; attempt++)
        {
            try
            {
                var token = await _session.GetAccessTokenAsync(stop).ConfigureAwait(false) ?? throw new InvalidOperationException("not signed in");
                using var battlelog = await BattlelogSession.CreateAsync(token, stop).ConfigureAwait(false);
                var form = await BattlelogVisibility.ReadAsync(battlelog, _section, stop).ConfigureAwait(false);
                if (!form.Visible) return;
                var changed = await BattlelogVisibility.TurnInvisibleAsync(battlelog, _section, form, stop).ConfigureAwait(false);
                _reporter.Info("Battlelog: presence turned off, you appear offline.");
                if (changed.Count > 0)
                    _reporter.Warn($"Battlelog changed other profile settings while turning presence off: {string.Join(", ", changed)}. Check them in Battlelog's profile settings.");
                return;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _reporter.Warn($"Couldn't turn Battlelog presence off ({ex.GetType().Name}: {ex.Message}){(attempt < 4 ? $"; retrying in {delay.TotalSeconds:0} s" : "")}.");
            }
            try { await Task.Delay(delay, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            delay *= 2;
        }
    }
}
