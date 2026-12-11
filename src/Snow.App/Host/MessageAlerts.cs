namespace Snow.App;

internal sealed class MessageAlerts(Action<string, string, string> show, Func<string, bool> isUnread, Action<string> failed, TimeSpan between, CancellationToken stop)
{
    private static readonly TimeSpan LongestNap = TimeSpan.FromMilliseconds(250);

    private readonly Dictionary<string, (string Name, string Text, int Count)> _waiting = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _shownAt = new(StringComparer.Ordinal);
    private bool _running;

    public void Add(string pd, string name, string text)
    {
        lock (_waiting)
        {
            _waiting[pd] = (name, text, _waiting.GetValueOrDefault(pd).Count + 1);
            if (_running) return;
            _running = true;
        }
        _ = Task.Run(RunAsync, CancellationToken.None);
    }

    private async Task RunAsync()
    {
        while (true)
        {
            string pd;
            (string Name, string Text, int Count) alert;
            TimeSpan wait;
            lock (_waiting)
            {
                if (_waiting.Count == 0 || stop.IsCancellationRequested) { _running = false; return; }
                var now = DateTime.UtcNow;
                pd = _waiting.Keys.MinBy(DueAt)!;
                alert = _waiting[pd];
                wait = DueAt(pd) - now;
                if (wait <= TimeSpan.Zero)
                {
                    _waiting.Remove(pd);
                    _shownAt[pd] = now;
                }
            }
            if (wait > TimeSpan.Zero)
            {
                try { await Task.Delay(wait < LongestNap ? wait : LongestNap, stop).ConfigureAwait(false); } catch (OperationCanceledException) { }
                continue;
            }
            try
            {
                if (isUnread(pd)) show(pd, alert.Name, alert.Count == 1 ? alert.Text : $"{alert.Count} new messages: {alert.Text}");
            }
            catch (Exception ex) { failed(ex.Message); }
        }
    }

    private DateTime DueAt(string pd) => _shownAt.TryGetValue(pd, out var at) ? at + between : DateTime.MinValue;
}
