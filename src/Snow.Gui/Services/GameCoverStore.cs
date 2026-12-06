using Avalonia.Media.Imaging;
using Snow.App;
using Snow.Content.Library;

namespace Snow.Gui.Services;

public sealed class GameCoverStore(SnowSession session) : IDisposable
{
    private readonly ImageCache _cache = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "covers"), ".jpg");
    private readonly Dictionary<string, Task<Bitmap?>> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly SemaphoreSlim _lookups = new(2);

    public Task<Bitmap?> GetAsync(string slug)
    {
        lock (_lock)
        {
            if (_loading.TryGetValue(slug, out var known)) return known;
            var task = Task.Run(() => LoadAsync(slug));
            _loading[slug] = task;
            return task;
        }
    }

    private async Task<Bitmap?> LoadAsync(string slug)
    {
        try
        {
            var local = Path.Combine(LibraryService.DefaultArtDirectory, slug, "cover.jpg");
            if (File.Exists(local)) return Decode(await File.ReadAllBytesAsync(local).ConfigureAwait(false));
            var result = await _cache.GetAsync(slug, () => FetchAsync(slug)).ConfigureAwait(false);
            if (result.Outcome == FetchOutcome.Failed) { lock (_lock) _loading.Remove(slug); }
            return result.Bytes is { } bytes ? Decode(bytes) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }

    private async Task<FetchedImage> FetchAsync(string slug)
    {
        await _lookups.WaitAsync().ConfigureAwait(false);
        try
        {
            using var sal = await session.CreateSalAsync().ConfigureAwait(false);
            if (sal is null) return FetchedImage.Failed;
            var images = await new GameArtService(sal).GetAsync(slug, CancellationToken.None).ConfigureAwait(false);
            var cover = images.FirstOrDefault(i => i.Name == "cover") ?? images.FirstOrDefault(i => i.Name == "keyart-9x16");
            return cover is null ? FetchedImage.None : await _cache.FetchAsync(cover.Url).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SalGraphQlException) { return FetchedImage.Failed; }
        finally { _lookups.Release(); }
    }

    private static Bitmap? Decode(byte[] bytes)
    {
        try { using var stream = new MemoryStream(bytes); return Bitmap.DecodeToWidth(stream, 240); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }

    public void Dispose()
    {
        _cache.Dispose();
        _lookups.Dispose();
    }
}
