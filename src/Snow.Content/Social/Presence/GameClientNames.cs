using System.Collections.Concurrent;
using System.Text.Json;

namespace Snow.Content.Social.Presence;

internal sealed class GameClientNames
{
    public static readonly GameClientNames Shared = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "game-clients.json"));

    private readonly string _path;
    private readonly Lock _gate = new();
    private ConcurrentDictionary<string, string>? _names;

    public GameClientNames(string path) => _path = path;

    public string? Find(string clientId) =>
        Names().TryGetValue(clientId, out var name) ? name : null;

    public bool Knows(string clientId) => Names().ContainsKey(clientId);

    public void Store(string clientId, string displayName)
    {
        var name = displayName.Replace("™", "").Replace("®", "").Trim();
        if (name.Length == 0) return;
        var names = Names();
        names[clientId] = name;
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, JsonSerializer.Serialize(new SortedDictionary<string, string>(names, StringComparer.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private ConcurrentDictionary<string, string> Names()
    {
        if (_names is { } names) return names;
        lock (_gate)
        {
            if (_names is not null) return _names;
            var loaded = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(_path) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) is { } stored)
                    foreach (var (id, name) in stored) loaded[id] = name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            return _names = loaded;
        }
    }
}
