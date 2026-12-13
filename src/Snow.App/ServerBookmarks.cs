using Snow.Core.IO;
using System.Text.Json;

namespace Snow.App;

public sealed record ServerRef(string Game, string Guid, string? Name, DateTimeOffset At);

public static class ServerBookmarks
{
    private const int RecentKept = 15;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private sealed record Store(List<ServerRef> Favorites, List<ServerRef> Recent);

    public static string Directory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow");

    private static string StorePath => Path.Combine(Directory, "servers.json");
    private static string LastListPath => Path.Combine(Directory, "last-servers.json");

    public static IReadOnlyList<ServerRef> Favorites => Load().Favorites;

    public static IReadOnlyList<ServerRef> Recent => Load().Recent;

    public static bool AddFavorite(string game, string guid, string? name)
    {
        lock (Gate)
        {
            var store = Load();
            var existing = store.Favorites.FindIndex(f => Same(f, game, guid));
            if (existing >= 0 && (name is null || store.Favorites[existing].Name == name)) return false;
            var entry = new ServerRef(game, guid, name ?? (existing >= 0 ? store.Favorites[existing].Name : null), DateTimeOffset.Now);
            if (existing >= 0) store.Favorites[existing] = entry; else store.Favorites.Add(entry);
            Save(store);
            return true;
        }
    }

    public static bool RemoveFavorite(string game, string guid)
    {
        lock (Gate)
        {
            var store = Load();
            if (store.Favorites.RemoveAll(f => Same(f, game, guid)) == 0) return false;
            Save(store);
            return true;
        }
    }

    public static void AddRecent(string game, string guid, string? name)
    {
        if (string.IsNullOrEmpty(guid)) return;
        lock (Gate)
        {
            try
            {
                var store = Load();
                var old = store.Recent.FirstOrDefault(r => Same(r, game, guid));
                store.Recent.RemoveAll(r => Same(r, game, guid));
                store.Recent.Insert(0, new ServerRef(game, guid, name ?? old?.Name ?? store.Favorites.FirstOrDefault(f => Same(f, game, guid))?.Name, DateTimeOffset.Now));
                if (store.Recent.Count > RecentKept) store.Recent.RemoveRange(RecentKept, store.Recent.Count - RecentKept);
                Save(store);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static string? NameOf(string game, string guid)
    {
        var store = Load();
        return store.Recent.Concat(store.Favorites).FirstOrDefault(r => Same(r, game, guid) && !string.IsNullOrEmpty(r.Name))?.Name;
    }

    public static void NameRecent(string game, string guid, string name)
    {
        lock (Gate)
        {
            try
            {
                var store = Load();
                var at = store.Recent.FindIndex(r => Same(r, game, guid));
                if (at < 0 || store.Recent[at].Name == name) return;
                store.Recent[at] = store.Recent[at] with { Name = name };
                Save(store);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static void RememberList(IReadOnlyList<GameServer> shown)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(LastListPath, JsonSerializer.Serialize(shown, Json));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static IReadOnlyList<GameServer> LastList()
    {
        try { return File.Exists(LastListPath) ? JsonSerializer.Deserialize<List<GameServer>>(File.ReadAllText(LastListPath), Json) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return new List<GameServer>(); }
    }

    public static GameServer? FromLastList(int number)
    {
        var list = LastList();
        return number >= 1 && number <= list.Count ? list[number - 1] : null;
    }

    private static bool Same(ServerRef r, string game, string guid) =>
        r.Game == game && string.Equals(r.Guid, guid, StringComparison.OrdinalIgnoreCase);

    private static Store Load()
    {
        try
        {
            if (File.Exists(StorePath) && JsonSerializer.Deserialize<Store>(File.ReadAllText(StorePath), Json) is { } s)
                return new Store(s.Favorites ?? new(), s.Recent ?? new());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new Store(new(), new());
    }

    private static void Save(Store store) => AtomicFile.WriteAllText(StorePath, JsonSerializer.Serialize(store, Json));
}
