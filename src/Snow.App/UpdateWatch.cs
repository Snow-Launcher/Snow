using System.Text.Json;

namespace Snow.App;

public sealed record UpdateNotice(string GameId, string Name, string? From, string? To, string? Dir = null);

public static class UpdateWatch
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private sealed record State(DateTimeOffset LastCheck, List<UpdateNotice> Updates);

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "updates.json");

    public static (DateTimeOffset LastCheck, IReadOnlyList<UpdateNotice> Updates) Last()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath), Json) is { } state)
                return (state.LastCheck, state.Updates ?? new List<UpdateNotice>());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return (DateTimeOffset.MinValue, Array.Empty<UpdateNotice>());
    }

    public static async Task<IReadOnlyList<UpdateNotice>> CheckAsync(LibraryService library, GameUpdates service, IReporter? reporter,
        CancellationToken cancellationToken = default)
    {
        var updates = new List<UpdateNotice>();
        foreach (var game in await library.InstalledGamesAsync(cancellationToken).ConfigureAwait(false))
        {
            if (string.IsNullOrEmpty(game.Profile.OfferId)) continue;
            try
            {
                var check = await service.CheckUpdateAsync(game.Profile, game.InstallDir, cancellationToken).ConfigureAwait(false);
                if (check.State == UpdateState.Available)
                    updates.Add(new UpdateNotice(game.Profile.Id, game.Profile.DisplayName,
                        check.BaseUpToDate ? null : check.Installed, check.BaseUpToDate ? null : check.Live, game.InstallDir));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { Fallback.Report(reporter, $"The update check for {game.Profile.DisplayName}", ex); }
        }
        Record(updates);
        return updates;
    }

    private static string NotifiedPath => Path.Combine(Path.GetDirectoryName(FilePath)!, "updates-notified.json");

    private static readonly Lock NotifiedGate = new();

    public static bool FirstNotice(UpdateNotice update)
    {
        lock (NotifiedGate) return FirstNoticeLocked(update);
    }

    private static bool FirstNoticeLocked(UpdateNotice update)
    {
        var key = $"{update.GameId}|{update.To}";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(NotifiedPath) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(NotifiedPath), Json) is { } list) seen.UnionWith(list);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        if (!seen.Add(key)) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NotifiedPath)!);
            Snow.Core.IO.AtomicFile.WriteAllText(NotifiedPath, JsonSerializer.Serialize(seen.Order(StringComparer.Ordinal).ToList(), Json));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return true;
    }

    public static void Record(IReadOnlyList<UpdateNotice> updates)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            Snow.Core.IO.AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(new State(DateTimeOffset.Now, updates.ToList()), Json));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Forget(string gameId)
    {
        var (last, updates) = Last();
        if (last == DateTimeOffset.MinValue || updates.All(u => u.GameId != gameId)) return;
        try
        {
            Snow.Core.IO.AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(new State(last, updates.Where(u => u.GameId != gameId).ToList()), Json));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static string Describe(UpdateNotice u) =>
        $"Update available for {u.Name}{(u.From is { } from && u.To is { } to ? $" ({from} -> {to})" : "")}. Run: snow update {u.GameId}";
}
