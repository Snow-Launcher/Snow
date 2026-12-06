using Snow.Core.IO;
using System.Text.Json;

namespace Snow.App;

public static class KnownFriends
{
    private static readonly Lock Gate = new();

    private static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "friends-known.json");

    public static void Remember(string accountId, IEnumerable<string> pds)
    {
        lock (Gate)
        {
            var all = Load();
            all[accountId] = pds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            try
            {
                AtomicFile.WriteAllText(StorePath, JsonSerializer.Serialize(all));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static HashSet<string> All()
    {
        lock (Gate) return Load().Values.SelectMany(p => p).ToHashSet(StringComparer.Ordinal);
    }

    private static Dictionary<string, List<string>> Load()
    {
        try
        {
            return File.Exists(StorePath) && JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(StorePath)) is { } known
                ? known : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
}
