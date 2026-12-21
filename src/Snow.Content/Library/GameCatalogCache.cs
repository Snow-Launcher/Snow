using System.Text.Json;
using Snow.Core.Game;

namespace Snow.Content.Library;

public static class GameCatalogCache
{
    private static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "catalog");

    private static string PathFor(string key) => Path.Combine(Dir, key + ".json");

    public static string? Save(string key, GameCatalogEntry entry)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathFor(key), JsonSerializer.Serialize(entry));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Snow could not save game details to {Dir}: {ex.Message}";
        }
    }

    public static string OfferKey(string offerId) => "offer-" + string.Concat(offerId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    public static GameCatalogEntry? FindByOffer(string offerId)
    {
        if (Load(OfferKey(offerId)) is { } direct) return direct;
        try
        {
            if (!Directory.Exists(Dir)) return null;
            foreach (var file in Directory.EnumerateFiles(Dir, "*.json"))
            {
                if (Load(Path.GetFileNameWithoutExtension(file)) is { } entry && string.Equals(entry.OfferId, offerId, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    public static string? KeyForContent(string contentId)
    {
        if (contentId.Length == 0) return null;
        try
        {
            if (!Directory.Exists(Dir)) return null;
            return Directory.EnumerateFiles(Dir, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>()
                .Where(key => !key.StartsWith("offer-", StringComparison.Ordinal))
                .OrderBy(key => KnownGames.ByAlias(key) is null)
                .ThenBy(key => key, StringComparer.Ordinal)
                .FirstOrDefault(key => string.Equals(Load(key)?.ContentId, contentId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static GameCatalogEntry? LoadFresh(string key, TimeSpan maxAge)
    {
        try
        {
            var path = PathFor(key);
            return File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < maxAge ? Load(key) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static GameCatalogEntry? Complete(GameCatalogEntry? entry) => entry is null ? null : entry with
    {
        OfferId = entry.OfferId ?? "",
        ContentId = entry.ContentId ?? "",
        DisplayName = entry.DisplayName ?? "",
        RegistryKey = entry.RegistryKey ?? "",
        RegistryValue = entry.RegistryValue ?? "",
        ExecutableName = entry.ExecutableName ?? "",
        InstallationDirectory = entry.InstallationDirectory ?? "",
        ExecuteParameters = entry.ExecuteParameters ?? "",
        ExecutePathOverride = entry.ExecutePathOverride ?? "",
    };

    public static GameCatalogEntry? Load(string key)
    {
        try
        {
            var path = PathFor(key);
            return File.Exists(path) ? Complete(JsonSerializer.Deserialize<GameCatalogEntry>(File.ReadAllText(path))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
