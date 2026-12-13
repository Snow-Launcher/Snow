using System.Globalization;
using System.Text.Json;
using Snow.Core.Battlelog;
using Snow.Core.IO;

namespace Snow.App;

internal sealed class BattlelogAccessLog(string path, Action<string> note)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly Lock _gate = new();

    internal sealed record Known(IReadOnlyList<string>? Owned, long LastPost);

    public void SignedIn(string account, string? name, IReadOnlyList<string> owned)
    {
        note($"Battlelog: signed in as {name ?? account}, which has {owned.Count} games and expansions there.");
        lock (_gate)
        {
            var all = Load();
            var known = all.GetValueOrDefault(account);
            if (known?.Owned is { } before)
            {
                Changed("now also has", owned.Except(before).ToList());
                Changed("no longer has", before.Except(owned).ToList());
            }
            if (known?.Owned is not null && known.Owned.SequenceEqual(owned)) return;
            all[account] = new Known(owned, known?.LastPost ?? 0);
            Save(all);
        }

        void Changed(string what, List<string> items)
        {
            if (items.Count > 0) note($"Battlelog: {name ?? account} {what} {items.Count}: {string.Join(", ", items)}.");
        }
    }

    public void SawFeed(string account, string? name, string feed)
    {
        var posts = BattlelogAccess.StartedPlayingPosts(feed);
        if (posts.Count == 0) return;
        lock (_gate)
        {
            var all = Load();
            var known = all.GetValueOrDefault(account);
            var fresh = posts.Where(p => p.ToUnixTimeSeconds() > (known?.LastPost ?? 0)).ToList();
            if (fresh.Count == 0) return;
            note($"Battlelog: {fresh.Count} \"started playing\" posts on the profile of {name ?? account}, from {Time(fresh[0])} to {Time(fresh[^1])}.");
            all[account] = new Known(known?.Owned, fresh[^1].ToUnixTimeSeconds());
            Save(all);
        }
    }

    private static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private Dictionary<string, Known> Load()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllText(path), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private void Save(Dictionary<string, Known> all)
    {
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(all, Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
