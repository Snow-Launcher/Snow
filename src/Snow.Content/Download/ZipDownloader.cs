using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using Snow.Core.Net;

namespace Snow.Content.Download;

public sealed class ZipDownloader
{
    private const uint LocalHeaderSignature = 0x04034b50;
    private const int MaxAttempts = 5;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient? _http;
    private readonly ConcurrentDictionary<int, Lazy<HttpClient>> _clients = new();
    private readonly string _url;
    private readonly DownloadThrottle? _throttle;

    public ZipDownloader(string url, HttpClient? http = null, DownloadThrottle? throttle = null)
    {
        _url = url;
        _http = http;
        _throttle = throttle;
    }

    private HttpClient Http
    {
        get
        {
            if (_http is not null) return _http;
            var buffer = _throttle?.ReceiveBuffer ?? 0;
            return _clients.GetOrAdd(buffer, size => new(() => SnowHttp.Create(size > 0 ? size : null))).Value;
        }
    }

    public async Task<long> DownloadEntryAsync(
        ZipEntry entry, string destPath, Action<long>? onProgress, CancellationToken cancellationToken, Action<int>? onReceived = null)
    {
        if (entry.IsDirectory) return 0;

        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

        if (entry.CompressedSize == 0 && entry.UncompressedSize == 0)
        {
            await using var empty = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
            return 0;
        }

        for (var attempt = 1; ; attempt++)
        {
            long attemptBytes = 0;
            try
            {
                return await DownloadOnceAsync(entry, destPath, n => { attemptBytes += n; onProgress?.Invoke(n); },
                    onReceived, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
                when (attempt < MaxAttempts && !cancellationToken.IsCancellationRequested && HttpRetry.IsTransient(ex))
            {
                if (attemptBytes != 0) onProgress?.Invoke(-attemptBytes);
                var delay = TimeSpan.FromMilliseconds(Math.Min(8000, 500 * Math.Pow(2, attempt - 1)));
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<long> DownloadOnceAsync(
        ZipEntry entry, string destPath, Action<long> onChunk, Action<int>? onReceived, CancellationToken cancellationToken)
    {
        var dataOffset = await ResolveDataOffsetAsync(entry, cancellationToken).ConfigureAwait(false);

        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        request.Headers.Range = new RangeHeaderValue(dataOffset, dataOffset + entry.CompressedSize - 1);
        using var response = await Http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            throw new IOException($"Expected 206 for '{entry.Name}', got {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var network = new DownloadBodyStream(body, _throttle, ReadTimeout, onReceived);

        var crc = new Crc32();
        long written;
        await using (var output = new FileStream(
            destPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            written = entry.Method switch
            {
                ZipEntry.MethodStored => await CopyHashingAsync(network, output, crc, onChunk, cancellationToken)
                    .ConfigureAwait(false),
                ZipEntry.MethodDeflate => await InflateHashingAsync(network, output, crc, onChunk, cancellationToken)
                    .ConfigureAwait(false),
                _ => throw new NotSupportedException($"Unsupported ZIP compression method {entry.Method} for '{entry.Name}'."),
            };
        }

        if (entry.Crc32 != 0 && crc.Value != entry.Crc32)
        {
            try { File.Delete(destPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw new InvalidDataException(
                $"CRC mismatch for '{entry.Name}': expected {entry.Crc32:x8}, got {crc.Value:x8}.");
        }
        return written;
    }

    private async Task<long> ResolveDataOffsetAsync(ZipEntry entry, CancellationToken cancellationToken)
    {
        var header = await GetRangeAsync(entry.LocalHeaderOffset, entry.LocalHeaderOffset + 29, cancellationToken)
            .ConfigureAwait(false);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalHeaderSignature)
        {
            throw new InvalidDataException($"Local header signature missing for '{entry.Name}'.");
        }
        int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26));
        int extraLen = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
        return entry.LocalHeaderOffset + 30 + nameLen + extraLen;
    }

    private static async Task<long> CopyHashingAsync(
        Stream source, Stream dest, Crc32 crc, Action<long> onChunk, CancellationToken cancellationToken)
    {
        var buffer = new byte[1 << 16];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;

            crc.Append(buffer.AsSpan(0, read));
            await dest.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
            onChunk(read);
        }
        return total;
    }

    private static async Task<long> InflateHashingAsync(
        Stream source, Stream dest, Crc32 crc, Action<long> onChunk, CancellationToken cancellationToken)
    {
        await using var inflate = new DeflateStream(source, CompressionMode.Decompress, leaveOpen: true);
        return await CopyHashingAsync(inflate, dest, crc, onChunk, cancellationToken).ConfigureAwait(false);
    }

    private Task<byte[]> GetRangeAsync(long from, long to, CancellationToken cancellationToken) =>
        HttpRetry.RunAsync(async token =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _url);
            request.Headers.Range = new RangeHeaderValue(from, to);
            using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                throw new IOException($"Expected 206 Partial Content, got {(int)response.StatusCode}.");
            }
            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }, cancellationToken);
}
