using System.Globalization;
using System.Text.Json;
using Snow.Content.Library;

namespace Snow.App;

public sealed record EaPlay(string Level, DateTimeOffset End, bool Recurring)
{
    public string Name => Level.Equals("PRO", StringComparison.OrdinalIgnoreCase) ? "EA Play Pro" : "EA Play";

    public string Describe() =>
        $"{Name} · {(Recurring ? "renews" : "ends")} {End.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
}

public sealed class EaPlayMembership(SnowSession session)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(12);

    private static readonly TimeSpan NoneFresh = TimeSpan.FromMinutes(5);

    private sealed record Known(DateTimeOffset Checked, string? Level, DateTimeOffset? End, bool Recurring);

    private readonly Lock _gate = new();

    private static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "subscriptions.json");

    public async Task<EaPlay?> GetAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        Dictionary<string, Known> all;
        lock (_gate) all = Load();
        if (all.TryGetValue(accountId, out var known) && IsFresh(known.Checked, known.Level is not null ? known.End : null, now))
            return Of(known, now);
        try
        {
            using var sal = await session.CreateSalForAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (sal is null) return known is null ? null : Of(known, now);
            var data = await sal.RawQueryAsync("{ me { subscriptions { level status end recurring } } }", new { }, cancellationToken).ConfigureAwait(false);
            var active = Read(data, now);
            var fresh = new Known(now, active?.Level, active?.End, active?.Recurring ?? false);
            lock (_gate)
            {
                all = Load();
                all[accountId] = fresh;
                Save(all);
            }
            return active;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SalGraphQlException or InvalidOperationException or JsonException)
        {
            return known is null ? null : Of(known, now);
        }
    }

    public static bool IsFresh(DateTimeOffset checkedAt, DateTimeOffset? end, DateTimeOffset now) =>
        end is { } until ? now - checkedAt < Fresh && until > now : now - checkedAt < NoneFresh;

    public static EaPlay? Read(JsonElement data, DateTimeOffset now)
    {
        if (!data.TryGetProperty("me", out var me) || !me.TryGetProperty("subscriptions", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        EaPlay? best = null;
        foreach (var s in list.EnumerateArray())
        {
            if (Text(s, "status") is not { } status || !status.StartsWith("ACTIVE", StringComparison.Ordinal) || Text(s, "level") is not { Length: > 0 } level) continue;
            if (!DateTimeOffset.TryParse(Text(s, "end"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var end) || end <= now) continue;
            var recurring = s.TryGetProperty("recurring", out var r) && r.ValueKind == JsonValueKind.True && !status.Contains("EXPIRED", StringComparison.Ordinal);
            if (best is null || end > best.End) best = new EaPlay(level, end, recurring);
        }
        return best;
    }

    private static EaPlay? Of(Known known, DateTimeOffset now) =>
        known is { Level: { } level, End: { } end } && end > now ? new EaPlay(level, end, known.Recurring) : null;

    private static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Dictionary<string, Known> Load()
    {
        try
        {
            return File.Exists(StorePath) && JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllText(StorePath)) is { } known ? known : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private static void Save(Dictionary<string, Known> all)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var temp = StorePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all));
            File.Move(temp, StorePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
