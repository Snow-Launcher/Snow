using Snow.Gui.ViewModels;
using Snow.App;
using System.Security.Cryptography;
using Avalonia.Media.Imaging;

namespace Snow.Gui.Services;

public sealed class AvatarStore : IDisposable
{
    private const string EaDefault = Snow.Content.Social.AvatarCache.EaDefaultSha256;

    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "avatars");

    private static readonly string FlatPicturesKeptFolder = Path.Combine(Root, "app");

    private readonly ImageCache _cache = new(Path.Combine(Root, "app-v2"), userAgent: null);
    private readonly SemaphoreSlim _gate = new(6);
    private readonly SemaphoreSlim _lookups = new(1);
    private readonly Dictionary<string, Task<Bitmap?>> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public AvatarStore(GuiReporter reporter) => UiTask.Run(Task.Run(() =>
    {
        RemoveFlatPicturesKept(reporter);
        DropOthersAfterAWeek();
    }));

    private static readonly TimeSpan OthersKept = TimeSpan.FromDays(7);

    private static void DropOthersAfterAWeek()
    {
        var friends = KnownFriends.All();
        if (friends.Count == 0) return;
        var folder = Path.Combine(Root, "app-v2");
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder).ToList())
            {
                var key = Path.GetFileNameWithoutExtension(file);
                if (friends.Contains(key) || key.StartsWith("account-", StringComparison.Ordinal)) continue;
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > OthersKept) File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void RemoveFlatPicturesKept(GuiReporter reporter)
    {
        try
        {
            if (Directory.Exists(FlatPicturesKeptFolder)) Directory.Delete(FlatPicturesKeptFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reporter.Warn($"Couldn't remove the old player picture cache {FlatPicturesKeptFolder}: {ex.Message}");
        }
    }

    public bool IsKept(string key) => _cache.IsKept(key);

    private static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(7);
    private readonly HashSet<string> _refreshed = new(StringComparer.OrdinalIgnoreCase);

    public async Task<Bitmap?> RefreshIfOldAsync(string key, string? eaUrl, string? gravatarMd5, Func<Task<string?>>? findGravatar, Func<Task<string?>>? findEaUrl)
    {
        lock (_lock) { if (!_cache.IsOlderThan(key, RefreshAfter) || !_refreshed.Add(key) || !KnownFriends.All().Contains(key)) return null; }
        try
        {
            var result = await FetchAsync(eaUrl, gravatarMd5, findGravatar, findEaUrl).ConfigureAwait(false);
            await _cache.ReplaceAsync(key, result).ConfigureAwait(false);
            if (result is not { Outcome: FetchOutcome.Picture, Bytes: { } bytes } || Decode(bytes) is not { } image) return null;
            lock (_lock) _loading[key] = Task.FromResult<Bitmap?>(image);
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }

    public Task<Bitmap?> GetAsync(string key, string? eaUrl, string? gravatarMd5, Func<Task<string?>>? findGravatar = null, Func<Task<string?>>? findEaUrl = null)
    {
        lock (_lock)
        {
            if (_loading.TryGetValue(key, out var known)) return known;
            var task = Task.Run(() => LoadAsync(key, eaUrl, gravatarMd5, findGravatar, findEaUrl));
            _loading[key] = task;
            return task;
        }
    }

    private async Task<Bitmap?> LoadAsync(string key, string? eaUrl, string? gravatarMd5, Func<Task<string?>>? findGravatar, Func<Task<string?>>? findEaUrl)
    {
        try
        {
            var result = await _cache.GetAsync(key, () => FetchAsync(eaUrl, gravatarMd5, findGravatar, findEaUrl)).ConfigureAwait(false);
            if (result.Outcome == FetchOutcome.Failed) ForgetLoad(key);
            return result.Bytes is { } bytes ? Decode(bytes) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }

    private void ForgetLoad(string key)
    {
        lock (_lock) _loading.Remove(key);
    }

    private async Task<FetchedImage> FetchAsync(string? eaUrl, string? gravatarMd5, Func<Task<string?>>? findGravatar, Func<Task<string?>>? findEaUrl)
    {
        if (eaUrl is null && findEaUrl is not null)
        {
            await _lookups.WaitAsync().ConfigureAwait(false);
            try { eaUrl = await findEaUrl().ConfigureAwait(false); }
            finally { _lookups.Release(); }
        }
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var failed = false;
            if (eaUrl is { Length: > 0 })
            {
                var ea = await _cache.FetchAsync(eaUrl.Replace("416x416", "208x208", StringComparison.Ordinal)).ConfigureAwait(false);
                if (ea is { Outcome: FetchOutcome.Picture, Bytes: { } bytes } && ShowsSomeone(bytes)) return ea;
                failed |= ea.Outcome == FetchOutcome.Failed;
            }
            if (gravatarMd5 is null && findGravatar is not null) gravatarMd5 = await findGravatar().ConfigureAwait(false);
            if (gravatarMd5 is { Length: 32 })
            {
                var gravatar = await _cache.FetchAsync($"https://secure.gravatar.com/avatar/{gravatarMd5}?s=208&d=404").ConfigureAwait(false);
                if (gravatar.Outcome == FetchOutcome.Picture) return gravatar;
                failed |= gravatar.Outcome == FetchOutcome.Failed;
            }
            return failed ? FetchedImage.Failed : FetchedImage.None;
        }
        finally { _gate.Release(); }
    }

    private static bool ShowsSomeone(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes)) != EaDefault && !IsFlat(bytes);

    public static bool NotFlat(byte[] bytes) => !IsFlat(bytes);

    private static bool IsFlat(byte[] bytes)
    {
        using var image = SkiaSharp.SKBitmap.Decode(bytes);
        if (image is null) return false;
        var first = image.GetPixel(0, 0);
        for (var y = 0; y < image.Height; y += Math.Max(1, image.Height / 24))
            for (var x = 0; x < image.Width; x += Math.Max(1, image.Width / 24))
            {
                var c = image.GetPixel(x, y);
                if (Math.Abs(c.Red - first.Red) + Math.Abs(c.Green - first.Green) + Math.Abs(c.Blue - first.Blue) > 24) return false;
            }
        return true;
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return Bitmap.DecodeToWidth(stream, 96);
    }

    public void Dispose()
    {
        _cache.Dispose();
        _gate.Dispose();
    }
}
