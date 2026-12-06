using System.Collections.Concurrent;
using System.Text.Json;
using Snow.Content.Library;

namespace Snow.Content.Social;

public sealed class AvatarCache
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public const string EaDefaultSha256 = "d76c293b3e9753b0692c140e43d1a063deea13ad7e56ea4a6d0f4dd31afb63e7";

    private readonly Func<CancellationToken, Task<SalGraphQlClient?>> _sal;
    private readonly Func<byte[], bool>? _showsSomeone;
    private readonly Func<string, CancellationToken, Task<string?>>? _gravatarFor;
    private readonly string _directory;
    private readonly ConcurrentDictionary<string, Task<string?>> _pending = new();

    public AvatarCache(Func<CancellationToken, Task<SalGraphQlClient?>> sal, string? directory = null,
        Func<byte[], bool>? showsSomeone = null, Func<string, CancellationToken, Task<string?>>? gravatarFor = null)
    {
        _sal = sal;
        _showsSomeone = showsSomeone;
        _gravatarFor = gravatarFor;
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "avatars", "game");
    }

    public bool ShowsSomeone(byte[] bytes) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) != EaDefaultSha256 && (_showsSomeone?.Invoke(bytes) ?? true);

    private async Task<(byte[] Bytes, string? Media)?> GravatarAsync(string pd, int size, CancellationToken cancellationToken)
    {
        if (_gravatarFor is null || await _gravatarFor(pd, cancellationToken).ConfigureAwait(false) is not { Length: 32 } md5) return null;
        using var response = await Http.GetAsync($"https://secure.gravatar.com/avatar/{md5}?s={Math.Clamp(size, 80, 512)}&d=404", cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        return (await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false), response.Content.Headers.ContentType?.MediaType);
    }

    public Task<string?> GetAsync(string pd, int size, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(pd) || !pd.All(char.IsAsciiDigit)) return Task.FromResult<string?>(null);
        var key = $"{pd}_{size}";
        var existing = Cached(pd, size);
        if (existing is not null && IsFresh(pd, size)) return Task.FromResult<string?>(existing);
        var task = _pending.GetOrAdd(key, _ => FetchAsync(pd, size, existing, cancellationToken));
        _ = task.ContinueWith(t => { if (!t.IsCompletedSuccessfully || t.Result is null) _pending.TryRemove(key, out _); }, TaskScheduler.Default);
        return existing is not null && !task.IsCompleted ? Task.FromResult<string?>(existing) : task;
    }

    private string? Cached(string pd, int size)
    {
        try
        {
            return Directory.Exists(_directory)
                ? Directory.EnumerateFiles(_directory, $"{pd}_{SizeClass(size)}.*")
                    .FirstOrDefault(f => !f.EndsWith(SourceSuffix, StringComparison.Ordinal) && !f.EndsWith(".part", StringComparison.Ordinal))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task<string?> FetchAsync(string pd, int size, string? existing, CancellationToken cancellationToken)
    {
        try
        {
            if (await _sal(cancellationToken).ConfigureAwait(false) is not { } sal) return existing;
            var data = await sal.RawQueryAsync(
                "query($pd: ID!) { playerByPd(pd: $pd) { avatar { large { width height path } medium { width height path } small { width height path } } } }",
                new { pd }, cancellationToken).ConfigureAwait(false);
            if (Pick(data, size) is not { } url) return existing;
            if (existing is not null && ReadSource(SourcePath(pd, size)) == url)
            {
                File.SetLastWriteTimeUtc(SourcePath(pd, size), DateTime.UtcNow);
                return existing;
            }

            using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return existing;
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var media = response.Content.Headers.ContentType?.MediaType;
            if (!ShowsSomeone(bytes) && await GravatarAsync(pd, size, cancellationToken).ConfigureAwait(false) is { } gravatar)
                (bytes, media) = gravatar;
            var extension = media switch
            {
                "image/png" => ".png",
                "image/gif" => ".gif",
                _ => ".jpg",
            };
            Directory.CreateDirectory(_directory);
            var file = Path.Combine(_directory, $"{pd}_{SizeClass(size)}{extension}");
            var temp = file + ".part";
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temp, file, overwrite: true);
            if (existing is not null && existing != file) File.Delete(existing);
            await File.WriteAllTextAsync(SourcePath(pd, size), url, cancellationToken).ConfigureAwait(false);
            return file;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return existing;
        }
    }

    private const string SourceSuffix = ".source";

    private static readonly TimeSpan FreshFor = TimeSpan.FromDays(1);

    private bool IsFresh(string pd, int size)
    {
        try { return DateTime.UtcNow - File.GetLastWriteTimeUtc(SourcePath(pd, size)) < FreshFor; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private string SourcePath(string pd, int size) => Path.Combine(_directory, $"{pd}_{SizeClass(size)}{SourceSuffix}");

    private static string? ReadSource(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string SizeClass(int size) => size <= 40 ? "small" : size <= 208 ? "medium" : "large";

    internal static string? Pick(JsonElement data, int size)
    {
        if (!data.TryGetProperty("playerByPd", out var player) || player.ValueKind != JsonValueKind.Object ||
            !player.TryGetProperty("avatar", out var avatar) || avatar.ValueKind != JsonValueKind.Object) return null;
        var images = new List<(int Width, string Path)>();
        foreach (var name in new[] { "small", "medium", "large" })
            if (avatar.TryGetProperty(name, out var img) && img.ValueKind == JsonValueKind.Object &&
                img.TryGetProperty("path", out var p) && p.GetString() is { Length: > 0 } path)
                images.Add((img.TryGetProperty("width", out var w) && w.TryGetInt32(out var width) ? width : 0, path));
        if (images.Count == 0) return null;
        return images.Where(i => i.Width >= size).OrderBy(i => i.Width).Select(i => i.Path).FirstOrDefault()
               ?? images.OrderByDescending(i => i.Width).First().Path;
    }
}
