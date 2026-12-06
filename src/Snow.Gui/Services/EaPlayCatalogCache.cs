using System.Text.Json;
using Snow.App;
using Snow.Content.Library;

namespace Snow.Gui.Services;

public sealed class EaPlayCatalogCache(EaPlayVault vault)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(1);

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "catalog", "ea-play");

    private readonly Dictionary<EaPlayTier, (DateTimeOffset Asked, Task<IReadOnlyList<VaultGame>> Task)> _asked = new();
    private readonly Lock _gate = new();

    public Task<IReadOnlyList<VaultGame>> GetAsync(EaPlayTier tier)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (_asked.TryGetValue(tier, out var asked) && now - asked.Asked < Fresh && !asked.Task.IsFaulted && !asked.Task.IsCanceled) return asked.Task;
            var task = Task.Run(() => LoadAsync(tier));
            _asked[tier] = (now, task);
            return task;
        }
    }

    private async Task<IReadOnlyList<VaultGame>> LoadAsync(EaPlayTier tier)
    {
        var file = FileOf(tier);
        var kept = Read(file);
        if (kept is not null && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh) return kept;
        try
        {
            var games = await vault.CatalogAsync(tier).ConfigureAwait(false);
            if (games.Count > 0) Keep(file, games);
            return games.Count > 0 || kept is null ? games : kept;
        }
        catch (Exception ex) when (kept is not null && ex is HttpRequestException or TaskCanceledException or InvalidOperationException
                                       or NotSignedInException or SalGraphQlException or JsonException)
        {
            return kept;
        }
    }

    private static string FileOf(EaPlayTier tier) => Path.Combine(Folder, tier.ToString().ToLowerInvariant() + ".json");

    private static List<VaultGame>? Read(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<List<VaultGame>>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    private static void Keep(string file, IReadOnlyList<VaultGame> games)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(games));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }
}
