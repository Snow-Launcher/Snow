using System.Collections.Concurrent;

namespace Snow.Content.Download;

public sealed record DownloadStats(
    int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, string CurrentFile, bool Skipped)
{
    public long BytesReceived { get; init; }
}

public sealed record DownloadResult(
    int Downloaded, int Skipped, long BytesWritten, long BytesTotal, IReadOnlyList<(string File, string Error)> Failures)
{
    public bool Success => Failures.Count == 0;

    public long BytesDownloaded { get; init; }
}

public sealed class GameDownloader
{
    private readonly ZipDownloader _downloader;
    private readonly HttpClient? _http;

    public int Concurrency { get; init; } = 16;

    public bool Resume { get; init; } = true;

    public bool VerifyExisting { get; init; }

    public GameDownloader(string url, HttpClient? http = null, DownloadThrottle? throttle = null)
    {
        _http = http;
        _downloader = new ZipDownloader(url, http, throttle);
    }

    public async Task<DownloadResult> DownloadAsync(
        IReadOnlyList<ZipEntry> entries, string targetDir, IProgress<DownloadStats>? progress,
        CancellationToken cancellationToken)
    {
        var files = entries.Where(e => !e.IsDirectory).ToList();
        var totalBytes = files.Sum(e => e.UncompressedSize);
        var fullOut = Path.GetFullPath(targetDir);
        Directory.CreateDirectory(fullOut);

        long bytesDone = 0;
        long downloadedBytes = 0;
        long received = 0;
        var filesDone = 0;
        var skipped = 0;
        long lastReportTick = 0;
        var failures = new ConcurrentBag<(string, string)>();

        void MaybeReport(string file, long bytes, bool force)
        {
            var now = Environment.TickCount64;
            if (!force)
            {
                var prev = Interlocked.Read(ref lastReportTick);
                if (now - prev < 100 || Interlocked.CompareExchange(ref lastReportTick, now, prev) != prev) return;
            }
            else
            {
                Interlocked.Exchange(ref lastReportTick, now);
            }
            progress?.Report(new DownloadStats(Volatile.Read(ref filesDone), files.Count, bytes, totalBytes, file, Skipped: false)
            {
                BytesReceived = Interlocked.Read(ref received),
            });
        }

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Concurrency),
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(files, options, async (entry, token) =>
        {
            var destPath = SafeDestination(fullOut, entry.Name);
            if (destPath is null)
            {
                failures.Add((entry.Name, "unsafe path (outside target directory)"));
                return;
            }

            if (Resume && IsComplete(destPath, entry))
            {
                var bd = Interlocked.Add(ref bytesDone, entry.UncompressedSize);
                Interlocked.Increment(ref filesDone);
                Interlocked.Increment(ref skipped);
                progress?.Report(new DownloadStats(Volatile.Read(ref filesDone), files.Count, bd, totalBytes, entry.Name, Skipped: true)
                {
                    BytesReceived = Interlocked.Read(ref received),
                });
                return;
            }

            try
            {
                await _downloader.DownloadEntryAsync(
                    entry, destPath,
                    delta => MaybeReport(entry.Name, Interlocked.Add(ref bytesDone, delta), force: false),
                    token, n => Interlocked.Add(ref received, n)).ConfigureAwait(false);
                Interlocked.Increment(ref filesDone);
                Interlocked.Add(ref downloadedBytes, entry.UncompressedSize);
                MaybeReport(entry.Name, Interlocked.Read(ref bytesDone), force: true);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failures.Add((entry.Name, ex.Message));
            }
        }).ConfigureAwait(false);

        return new DownloadResult(
            filesDone - skipped, skipped, Interlocked.Read(ref bytesDone), totalBytes, failures.ToArray())
        {
            BytesDownloaded = Interlocked.Read(ref downloadedBytes),
        };
    }

    private bool IsComplete(string destPath, ZipEntry entry)
    {
        var info = new FileInfo(destPath);
        if (!info.Exists || info.Length != entry.UncompressedSize) return false;
        if (!VerifyExisting) return true;

        var crc = new Crc32();
        using var stream = File.OpenRead(destPath);
        var buffer = new byte[1 << 16];
        int read;
        while ((read = stream.Read(buffer)) > 0) crc.Append(buffer.AsSpan(0, read));
        return entry.Crc32 == 0 || crc.Value == entry.Crc32;
    }

    private static string? SafeDestination(string fullOut, string entryName)
    {
        var dest = Path.GetFullPath(Path.Combine(fullOut, entryName.Replace('/', Path.DirectorySeparatorChar)));
        var root = fullOut.EndsWith(Path.DirectorySeparatorChar) ? fullOut : fullOut + Path.DirectorySeparatorChar;
        return dest.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? dest : null;
    }
}
