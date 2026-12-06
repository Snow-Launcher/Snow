using Avalonia.Media.Imaging;

namespace Snow.Gui.Services;

public sealed class MapArtStore : IDisposable
{
    private const string Cdn = "https://cdn.battlelog.com/bl-cdn/cdnprefix/develop-20260605/public/base";
    private const string HardlineCdn = "https://eaassets-a.akamaihd.net/battlelog/bb/bfh/gamedata/levels/imagelargewide";

    private static readonly Dictionary<string, string> Hardline = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mp_bank"] = "06130410",
        ["mp_bloodout"] = "6a47c962",
        ["mp_desert05"] = "3cb14f45",
        ["mp_downtown"] = "390dc575",
        ["mp_eastside"] = "5d477a12",
        ["mp_glades"] = "a8ffeed3",
        ["mp_growhouse"] = "8c96f664",
        ["mp_hills"] = "2915d285",
        ["mp_offshore"] = "bcd002a2",
        ["xp1_mallcops"] = "d2dcbb77",
        ["xp1_nights"] = "cf4ba4cc",
        ["xp1_projects"] = "62430d9d",
        ["xp1_sawmill"] = "91cbb0cd",
        ["xp25_bank"] = "861ba571",
        ["xp25_sawmill"] = "da395225",
        ["xp2_cargoship"] = "2986c968",
        ["xp2_coastal"] = "4c1ad3b6",
        ["xp2_museum02"] = "6206eb72",
        ["xp2_precinct7"] = "2338d59a",
        ["xp3_border"] = "81be02e7",
        ["xp3_cistern02"] = "0d354c8b",
        ["xp3_highway"] = "aba82cfc",
        ["xp3_traindodge"] = "b9eb5f82",
        ["xp4_alcatraz"] = "00d5aa99",
        ["xp4_cemetery"] = "26030a6b",
        ["xp4_chinatown"] = "99552ec1",
        ["xp4_snowcrash"] = "38fc1815",
    };

    private readonly ImageCache _cache = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "maps"));
    private readonly Dictionary<string, Task<Bitmap?>> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public static string? Url(string game, string? map)
    {
        if (string.IsNullOrWhiteSpace(map)) return null;
        var code = map.Trim().ToLowerInvariant();
        if (code.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_'))) return null;
        return game switch
        {
            "bf3" or "vu" => $"{Cdn}/bf3/map_images/992x164/{code}.jpg",
            "bf4" => $"{Cdn}/bf4/map_images/992x164/{code}.jpg",
            "bfh" => Hardline.TryGetValue(code, out var hash) ? $"{HardlineCdn}/{code}-{hash}.png" : null,
            _ => null,
        };
    }

    public Task<Bitmap?> GetAsync(string game, string? map)
    {
        if (Url(game, map) is not { } url) return Task.FromResult<Bitmap?>(null);
        var key = (game == "vu" ? "bf3" : game) + "_" + map!.Trim().ToLowerInvariant();
        lock (_lock)
        {
            if (_loading.TryGetValue(key, out var known)) return known;
            var task = Task.Run(() => LoadAsync(key, url));
            _loading[key] = task;
            return task;
        }
    }

    private async Task<Bitmap?> LoadAsync(string key, string url)
    {
        try
        {
            var result = await _cache.GetAsync(key, () => _cache.FetchAsync(url)).ConfigureAwait(false);
            if (result.Outcome == FetchOutcome.Failed) { lock (_lock) _loading.Remove(key); }
            return result.Bytes is { } bytes ? Decode(bytes) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }

    private static Bitmap? Decode(byte[] bytes)
    {
        try { using var stream = new MemoryStream(bytes); return new Bitmap(stream); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }

    public void Dispose() => _cache.Dispose();
}
