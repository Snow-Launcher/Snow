namespace Snow.App;

internal sealed class KeptSessions<TAccount, T>(Func<TAccount, Task<T>> signIn, Func<TAccount, T, Task<bool>> stillSignedIn, TimeProvider time)
    where TAccount : notnull where T : class
{
    internal static readonly TimeSpan TrustFor = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan Life = TimeSpan.FromHours(6);

    private readonly Lock _gate = new();
    private readonly Dictionary<TAccount, Entry> _entries = new();

    private sealed class Entry
    {
        public T? Session { get; set; }
        public DateTimeOffset Since { get; set; }
        public DateTimeOffset CheckedAt { get; set; }
        public Task<T>? Work { get; set; }
    }

    public Task<T> GetAsync(TAccount account, bool recheck, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(account, out var entry)) _entries[account] = entry = new Entry();
            if (entry.Work is { IsCompleted: false } running) return running.WaitAsync(cancellationToken);
            var now = time.GetUtcNow();
            var kept = entry.Session is not null && now - entry.Since < Life ? entry.Session : null;
            if (kept is not null && !recheck && now - entry.CheckedAt < TrustFor) return Task.FromResult(kept);
            entry.Work = Task.Run(() => RefreshAsync(account, entry, kept), CancellationToken.None);
            _ = entry.Work.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return entry.Work.WaitAsync(cancellationToken);
        }
    }

    public void Forget(T session)
    {
        lock (_gate)
            foreach (var entry in _entries.Values)
                if (ReferenceEquals(entry.Session, session)) entry.Session = null;
    }

    private async Task<T> RefreshAsync(TAccount account, Entry entry, T? kept)
    {
        if (kept is not null && await stillSignedIn(account, kept).ConfigureAwait(false))
        {
            lock (_gate)
            {
                if (ReferenceEquals(entry.Session, kept))
                {
                    entry.CheckedAt = time.GetUtcNow();
                    return kept;
                }
            }
        }
        var created = await signIn(account).ConfigureAwait(false);
        lock (_gate)
        {
            entry.Session = created;
            entry.Since = entry.CheckedAt = time.GetUtcNow();
        }
        return created;
    }
}
