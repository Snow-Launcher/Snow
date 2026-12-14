using System.Diagnostics;

namespace Snow.Content.Download;

public sealed class DownloadThrottle
{
    private static readonly TimeSpan MaxCredit = TimeSpan.FromMilliseconds(200);

    private const long MinReceiveBuffer = 32 << 10;
    private const long MaxReceiveBuffer = 4 << 20;
    private const int BuffersPerSecond = 50;

    private readonly object _gate = new();
    private long _bytesPerSecond;
    private TimeSpan _bookedUntil = Now;
    private TaskCompletionSource _changed = NewSignal();

    public long BytesPerSecond
    {
        get => Interlocked.Read(ref _bytesPerSecond);
        set
        {
            TaskCompletionSource changed;
            lock (_gate)
            {
                Interlocked.Exchange(ref _bytesPerSecond, Math.Max(0, value));
                _bookedUntil = Now;
                (changed, _changed) = (_changed, NewSignal());
            }
            changed.SetResult();
        }
    }

    public int? ReceiveBuffer => BytesPerSecond is > 0 and var rate
        ? (int)Math.Clamp(rate / BuffersPerSecond, MinReceiveBuffer, MaxReceiveBuffer) : null;

    public async ValueTask TakeAsync(int bytes, CancellationToken cancellationToken)
    {
        TimeSpan wait;
        Task changed;
        lock (_gate)
        {
            if (_bytesPerSecond <= 0) return;
            var now = Now;
            var start = _bookedUntil > now - MaxCredit ? _bookedUntil : now - MaxCredit;
            _bookedUntil = start + TimeSpan.FromSeconds((double)bytes / _bytesPerSecond);
            wait = _bookedUntil - now;
            changed = _changed.Task;
        }
        if (wait <= TimeSpan.Zero) return;
        await Task.WhenAny(Task.Delay(wait, cancellationToken), changed).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static TimeSpan Now => Stopwatch.GetElapsedTime(0);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
