using Snow.Core.IO;
using System.Text.Json;

namespace Snow.App;

internal sealed class CloudSaveStore(string? folder = null)
{
    private const int KeepBackups = 10;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "cloudsaves");

    public Dictionary<string, string> LoadState(string gameId)
    {
        try
        {
            var file = Path.Combine(Folder, gameId + ".json");
            if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file), Json) is { } state)
                return new Dictionary<string, string>(state, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public void SaveState(string gameId, Dictionary<string, string> state) =>
        AtomicFile.WriteAllText(Path.Combine(Folder, gameId + ".json"), JsonSerializer.Serialize(state, Json));

    public void Backup(string gameId, string cloudPath, string file, ref string? backupFolder) =>
        BackupBytes(gameId, cloudPath, File.ReadAllBytes(file), ref backupFolder);

    public void BackupBytes(string gameId, string cloudPath, byte[] bytes, ref string? backupFolder)
    {
        if (backupFolder is null)
        {
            var games = Path.Combine(Folder, "backups", gameId);
            backupFolder = Path.Combine(games, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture));
            if (Directory.Exists(games))
                foreach (var old in Directory.GetDirectories(games).Order(StringComparer.Ordinal).SkipLast(KeepBackups - 1))
                    try { Directory.Delete(old, recursive: true); } catch (IOException) { }
        }
        var target = Path.Combine(backupFolder, cloudPath.Replace("%", "", StringComparison.Ordinal).Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, bytes);
    }

    public static void WriteWhole(string file, byte[] bytes, DateTimeOffset? lastModified) =>
        AtomicFile.WriteAllBytes(file, bytes, lastModified);
}
