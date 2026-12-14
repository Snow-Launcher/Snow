namespace Snow.Content.Download;

public sealed class DownloadBodyStream(Stream inner, DownloadThrottle? throttle, TimeSpan stallTimeout, Action<int>? onReceived = null) : Stream
{
    private const int MinCappedRead = 4096;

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

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (throttle?.BytesPerSecond is > 0 and var rate && buffer.Length > Math.Max(MinCappedRead, rate / 8))
        {
            buffer = buffer[..(int)Math.Max(MinCappedRead, rate / 8)];
        }
        var read = await ReadInnerAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read == 0) return 0;
        onReceived?.Invoke(read);
        if (throttle is not null) await throttle.TakeAsync(read, cancellationToken).ConfigureAwait(false);
        return read;
    }

    private async ValueTask<int> ReadInnerAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(stallTimeout);
        try
        {
            return await inner.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Stalled read from CDN (no data within timeout).");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
