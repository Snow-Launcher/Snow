using System.Text.Json;
using Snow.Activation;
using Snow.Core.Platform;

namespace Snow.App;

public static class LicenseChecks
{
    private const int Kept = 64;
    private static readonly Lock Gate = new();

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "license-checks.json");

    public static string? Key(string contentId)
    {
        var license = LicenseStore.PathFor(contentId);
        if (!File.Exists(license)) return null;
        var where = Wine.IsNeeded ? PrefixIdentity(Wine.Prefix) : Environment.MachineName;
        return where is null ? null : $"{contentId}|{where}|{File.GetLastWriteTimeUtc(license).Ticks.ToString(CultureInfo.InvariantCulture)}{BlockedCards()}";
    }

    private static string BlockedCards() => GraphicsAccess.BlockedCards() is { Length: > 0 } blocked ? $"|{blocked}" : "";

    public static string? PrefixIdentity(string prefix)
    {
        var driveC = Path.Combine(prefix, "drive_c");
        return Directory.Exists(driveC)
            ? $"{Path.GetFullPath(prefix)}|{Directory.GetCreationTimeUtc(driveC).Ticks.ToString(CultureInfo.InvariantCulture)}"
            : null;
    }

    public static bool Passed(string key, string machineHash)
    {
        lock (Gate) return Load().TryGetValue(key, out var hash) && hash == machineHash;
    }

    public static void Remember(string key, string machineHash)
    {
        lock (Gate)
        {
            var checks = Load();
            checks[key] = machineHash;
            var kept = checks.TakeLast(Kept).ToDictionary(p => p.Key, p => p.Value);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                Snow.Core.IO.AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(kept));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static Dictionary<string, string> Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) is { } checks) return checks;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new Dictionary<string, string>();
    }
}
