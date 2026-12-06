using System.Text.Json;
using System.Text.Json.Nodes;
using Snow.Content.Servers;
using Snow.Content.Social.Presence;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record DiscordStatus(DateTimeOffset Started, string? ServerName = null, string? ServerId = null, string? Mode = null, string? Map = null,
    int? Players = null, int? MaxPlayers = null, string? GameText = null, string? JoinUrl = null)
{
    public string? Prefix { get; init; }

    public int? Pid { get; init; }

    public string? JoinSecret { get; init; }
}

public sealed class DiscordPresence : IDisposable
{
    private static readonly HashSet<string> OwnPresence = new(StringComparer.OrdinalIgnoreCase) { "r5apex", "r5apex_dx12" };
    private static bool HasOwnPresence(string processName) =>
        OwnPresence.Contains(processName) ||
        (processName.Equals("vu", StringComparison.OrdinalIgnoreCase) && (OperatingSystem.IsWindows() || DiscordBridge.IsRunning));

    public static string? VuAppId { get; set; } = "694812681940500530";

    private readonly IReporter _reporter;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (DiscordIpc Ipc, string LastSent, int? Pid)> _connections = new();
    private bool _warned;

    private readonly ISettingsStore _settings;

    public DiscordPresence(ISettingsStore settings, IReporter reporter)
    {
        _settings = settings;
        _reporter = reporter;
    }

    public Task UpdateAsync(Snow.Core.Game.GameProfile? game, DiscordStatus? status, CancellationToken cancellationToken = default) =>
        UpdateAsync(game is not null && status is not null ? [(game, status)] : [], cancellationToken);

    public async Task UpdateAsync(IReadOnlyList<(Snow.Core.Game.GameProfile Game, DiscordStatus Status)> games, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wanted = new Dictionary<string, (JsonObject Activity, int? Pid)>();
            if (_settings.Load().Discord)
                foreach (var (game, given) in games)
                {
                    if (HasOwnPresence(game.ProcessName)) continue;
                    var status = given;
                    var isVu = game.ProcessName.Equals("vu", StringComparison.OrdinalIgnoreCase);
                    var appId = isVu ? VuAppId ?? await DiscordGames.AppIdAsync("bf3", cancellationToken).ConfigureAwait(false)
                                     : await DiscordGames.AppIdAsync(game.ProcessName, cancellationToken).ConfigureAwait(false);
                    if (isVu && VuAppId is null) status = status with { Prefix = "Venice Unleashed" };
                    if (appId is not null) wanted[appId] = (Activity(status), status.Pid);
                }

            foreach (var gone in _connections.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
                await ClearAsync(gone, cancellationToken).ConfigureAwait(false);

            foreach (var (appId, (activity, pid)) in wanted)
            {
                var text = pid + activity.ToJsonString();
                try
                {
                    if (_connections.TryGetValue(appId, out var known) && known.LastSent == text) continue;
                    var ipc = known.Ipc ?? await DiscordIpc.ConnectAsync(appId, cancellationToken).ConfigureAwait(false);
                    if (ipc is null) return;
                    await ipc.SetActivityAsync(activity, pid, cancellationToken).ConfigureAwait(false);
                    _connections[appId] = (ipc, text, pid);
                    _warned = false;
                }
                catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException or JsonException or OperationCanceledException)
                {
                    if (_connections.Remove(appId, out var broken)) broken.Ipc.Dispose();
                    if (!_warned && !cancellationToken.IsCancellationRequested) _reporter.Warn($"Discord status: {ex.Message}");
                    _warned = true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException or JsonException or HttpRequestException or OperationCanceledException)
        {
            if (!_warned && !cancellationToken.IsCancellationRequested) _reporter.Warn($"Discord status: {ex.Message}");
            _warned = true;
        }
        finally { _gate.Release(); }
    }

    private async Task ClearAsync(string appId, CancellationToken cancellationToken)
    {
        if (!_connections.Remove(appId, out var connection)) return;
        try { await connection.Ipc.SetActivityAsync(null, connection.Pid, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or InvalidOperationException or OperationCanceledException) { }
        connection.Ipc.Dispose();
    }

    public static JsonObject Activity(DiscordStatus s)
    {
        var activity = new JsonObject
        {
            ["type"] = 0,
            ["timestamps"] = new JsonObject { ["start"] = s.Started.ToUnixTimeSeconds() },
        };
        var modeMap = string.Join(" · ", new[] { s.Mode, s.Map }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var details = Clip(s.Prefix is { Length: > 0 } prefix ? (s.ServerName is { Length: > 0 } server ? $"{prefix} · {server}" : prefix) : s.ServerName);
        var state = Clip(modeMap.Length > 0 ? modeMap : s.GameText);
        if (details is null && state is not null) (details, state) = (state, null);
        if (details is not null) activity["details"] = details;
        if (state is not null) activity["state"] = state;
        if (s.ServerId is { Length: > 0 } && s.Players is > 0 && s.MaxPlayers is > 0)
        {
            activity["party"] = new JsonObject
            {
                ["id"] = Clip(s.ServerId),
                ["size"] = new JsonArray(Math.Min(s.Players.Value, s.MaxPlayers.Value), s.MaxPlayers.Value),
            };
            if (s.JoinSecret is { Length: > 0 and <= 128 } secret)
            {
                activity["secrets"] = new JsonObject { ["join"] = secret };
                activity["instance"] = true;
            }
        }
        if (!activity.ContainsKey("secrets") && s.JoinUrl is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            activity["buttons"] = new JsonArray(new JsonObject { ["label"] = "Join server", ["url"] = url });
        return activity;
    }

    private static string? Clip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.Length < 2) text += " ";
        return text.Length <= 128 ? text : text[..127] + "…";
    }

    public static string? BattlelogUrl(SnowPlay? play) =>
        play is { Game: "bf3" or "bf4" or "bfh" } p && System.Guid.TryParse(p.Server, out _)
            ? $"https://battlelog.battlefield.com/{p.Game}/servers/show/pc/{p.Server}/"
            : null;

    public void Dispose()
    {
        foreach (var connection in _connections.Values) connection.Ipc.Dispose();
        _connections.Clear();
        _gate.Dispose();
    }
}

public static class DiscordGames
{
    private const string Url = "https://discord.com/api/v9/applications/detectable";
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Dictionary<string, string>? _byExe;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "discord-games.json");

    public static async Task<string?> AppIdAsync(string processName, CancellationToken cancellationToken = default)
    {
        var table = await TableAsync(cancellationToken).ConfigureAwait(false);
        return table.GetValueOrDefault(processName.ToLowerInvariant() + ".exe");
    }

    private static async Task<Dictionary<string, string>> TableAsync(CancellationToken cancellationToken)
    {
        if (_byExe is { } known) return known;
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_byExe is { } again) return again;
            string? json = null;
            var file = new FileInfo(FilePath);
            if (file.Exists && DateTime.UtcNow - file.LastWriteTimeUtc < KeepFor) json = await File.ReadAllTextAsync(FilePath, cancellationToken).ConfigureAwait(false);
            if (json is null)
            {
                try
                {
                    json = await Http.GetStringAsync(Url, cancellationToken).ConfigureAwait(false);
                    var table = Parse(json);
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(table), cancellationToken).ConfigureAwait(false);
                    return _byExe = table;
                }
                catch (HttpRequestException) when (file.Exists) { json = await File.ReadAllTextAsync(FilePath, cancellationToken).ConfigureAwait(false); }
            }
            return _byExe = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        }
        finally { Gate.Release(); }
    }

    public static Dictionary<string, string> Parse(string json)
    {
        var table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        foreach (var app in doc.RootElement.EnumerateArray())
        {
            if (!app.TryGetProperty("id", out var id) || id.GetString() is not { } appId) continue;
            if (!app.TryGetProperty("executables", out var exes) || exes.ValueKind != JsonValueKind.Array) continue;
            foreach (var exe in exes.EnumerateArray())
            {
                if (exe.TryGetProperty("os", out var os) && os.GetString() != "win32") continue;
                if (exe.TryGetProperty("is_launcher", out var launcher) && launcher.ValueKind == JsonValueKind.True) continue;
                if (exe.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } n)
                    table.TryAdd(n[(n.LastIndexOf('/') + 1)..].ToLowerInvariant(), appId);
            }
        }
        return table;
    }
}
