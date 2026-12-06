using System.Net;

namespace Snow.Gui.Services;

public enum FetchOutcome { Picture, None, Failed }

public sealed record FetchedImage(FetchOutcome Outcome, byte[]? Bytes = null)
{
    public static readonly FetchedImage None = new(FetchOutcome.None);
    public static readonly FetchedImage Failed = new(FetchOutcome.Failed);

    public static FetchedImage Of(byte[] bytes) => new(FetchOutcome.Picture, bytes);
}

public sealed class ImageCache : IDisposable
{
    private static readonly TimeSpan RetryNone = TimeSpan.FromDays(1);

    private readonly string _folder;
    private readonly string _extension;
    private readonly HttpClient _http;

    public ImageCache(string folder, string extension = ".img", string? userAgent = "Snow/1.0 (+https://github.com/Snow-Launcher/Snow)")
    {
        _folder = folder;
        _extension = extension;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        if (userAgent is not null) _http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    private static string SafeKey(string key) => string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    private string PictureFile(string key) => Path.Combine(_folder, SafeKey(key) + _extension);

    private string NoneFile(string key) => Path.Combine(_folder, SafeKey(key) + ".none");

    public bool HasPicture(string key) => File.Exists(PictureFile(key));

    public bool IsKnownNone(string key)
    {
        var none = NoneFile(key);
        return File.Exists(none) && DateTime.UtcNow - File.GetLastWriteTimeUtc(none) < RetryNone;
    }

    public bool IsKept(string key) => HasPicture(key) || IsKnownNone(key);

    public bool IsOlderThan(string key, TimeSpan age)
    {
        var file = PictureFile(key);
        return File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > age;
    }

    public async Task ReplaceAsync(string key, FetchedImage result)
    {
        if (result.Outcome == FetchOutcome.Failed) return;
        if (result.Outcome == FetchOutcome.None) File.Delete(PictureFile(key));
        await KeepAsync(key, result).ConfigureAwait(false);
    }

    public async Task<FetchedImage?> ReadKeptAsync(string key)
    {
        var file = PictureFile(key);
        if (File.Exists(file)) return FetchedImage.Of(await File.ReadAllBytesAsync(file).ConfigureAwait(false));
        return IsKnownNone(key) ? FetchedImage.None : null;
    }

    public async Task KeepAsync(string key, FetchedImage result)
    {
        if (result.Outcome == FetchOutcome.Failed) return;
        Directory.CreateDirectory(_folder);
        if (result is { Outcome: FetchOutcome.Picture, Bytes: { } bytes })
        {
            await File.WriteAllBytesAsync(PictureFile(key), bytes).ConfigureAwait(false);
            File.Delete(NoneFile(key));
        }
        else await File.WriteAllTextAsync(NoneFile(key), "").ConfigureAwait(false);
    }

    public async Task<FetchedImage> GetAsync(string key, Func<Task<FetchedImage>> fetch)
    {
        if (await ReadKeptAsync(key).ConfigureAwait(false) is { } kept) return kept;
        var fetched = await fetch().ConfigureAwait(false);
        await KeepAsync(key, fetched).ConfigureAwait(false);
        return fetched;
    }

    public async Task<FetchedImage> FetchAsync(string url)
    {
        try
        {
            using var response = await _http.GetAsync(url).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return FetchedImage.Of(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
            return IsDefinitelyMissing(response.StatusCode) ? FetchedImage.None : FetchedImage.Failed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return FetchedImage.Failed; }
    }

    private static bool IsDefinitelyMissing(HttpStatusCode status) => status is HttpStatusCode.NotFound or HttpStatusCode.Gone;

    public void Dispose() => _http.Dispose();
}
