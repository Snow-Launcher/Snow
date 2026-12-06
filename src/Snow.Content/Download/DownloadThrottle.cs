namespace Snow.Content.Download;

public sealed class DownloadThrottle
{
    private readonly object _gate = new();
    private long _bytesPerSecond;
    private double _available;
    private long _lastTicks = Environment.TickCount64;

    public long BytesPerSecond
    {
        get => Interlocked.Read(ref _bytesPerSecond);
        set { lock (_gate) { _bytesPerSecond = Math.Max(0, value); _available = 0; _lastTicks = Environment.TickCount64; } }
    }

    public async ValueTask TakeAsync(int bytes, CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                var rate = _bytesPerSecond;
                if (rate <= 0) return;
                var now = Environment.TickCount64;
                _available = Math.Min(rate, _available + (now - _lastTicks) * rate / 1000.0);
                _lastTicks = now;
                if (_available >= bytes || (_available >= 0 && bytes > rate)) { _available -= bytes; return; }
                wait = TimeSpan.FromMilliseconds(Math.Clamp((bytes - _available) * 1000.0 / rate, 5, 1000));
            }
            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }
    }

    public Stream Throttle(Stream source) => new Throttled(this, source);

    private sealed class Throttled(DownloadThrottle throttle, Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var rate = throttle.BytesPerSecond;
            if (rate > 0 && buffer.Length > rate / 8) buffer = buffer[..(int)Math.Max(4096, rate / 8)];
            var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read > 0) await throttle.TakeAsync(read, cancellationToken).ConfigureAwait(false);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
