using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snow.Content.Servers;

public enum BfGame { Bf3, Bf4, Bfh, Vu }

public sealed record BflistPlayer(string Name, int Team, int Squad, string? SquadLabel, int Score, int Kills, int Deaths, int Ping, int Rank = 0, int Type = 0);

public sealed record BflistServer(
    string Guid, string Ip, int Port, string Name, int NumPlayers, int MaxPlayers, string? Map, string? MapLabel,
    string? GameType, bool Password, bool? Ranked, bool? PunkBuster, string? Region, string? Country,
    IReadOnlyList<BflistPlayer> Players, IReadOnlyList<BflistTeam>? Teams = null);

public sealed record BflistTeam(double? Tickets);

public sealed class BflistClient
{
    private const string Api = "https://api.bflist.io/v2/";
    private const int PageSize = 100;
    private const int MaxPages = 30;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private static readonly Lazy<HttpClient> Shared = new(() =>
    {
        var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Snow/1.0 (+https://github.com/Snow-Launcher/Snow)");
        return http;
    });

    private readonly HttpClient _http;

    public BflistClient(HttpClient? http = null) => _http = http ?? Shared.Value;

    public static string Code(BfGame game) => game switch
    {
        BfGame.Bf3 => "bf3",
        BfGame.Bf4 => "bf4",
        BfGame.Bfh => "bfh",
        _ => "vu",
    };

    public async Task<IReadOnlyList<BflistServer>> ListServersAsync(BfGame game, CancellationToken cancellationToken = default)
    {
        var all = new List<BflistServer>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null, after = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var url = $"{Api}{Code(game)}/servers?perPage={PageSize}" +
                      (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}&after={Uri.EscapeDataString(after!)}");
            var page_ = await GetAsync<ServerPage>(url, cancellationToken).ConfigureAwait(false);
            if (page_?.Servers is not { Count: > 0 } servers) break;
            all.AddRange(servers.Select(Normalize).Where(s => seen.Add($"{s.Ip}:{s.Port}")));
            if (page_.HasMore != true || string.IsNullOrEmpty(page_.Cursor) || !cursors.Add(page_.Cursor)) break;
            cursor = page_.Cursor;
            after = $"{servers[^1].Ip}:{servers[^1].Port}";
        }
        return all;
    }

    public async Task<BflistServer?> GetServerAsync(BfGame game, string ip, int port, CancellationToken cancellationToken = default) =>
        await GetAsync<BflistServer>($"{Api}{Code(game)}/servers/{Uri.EscapeDataString(ip)}:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}", cancellationToken).ConfigureAwait(false) is { } s
            ? Normalize(s) : null;

    public async Task<BflistServer?> FindPlayerServerAsync(BfGame game, string playerName, CancellationToken cancellationToken = default) =>
        await GetAsync<BflistServer>($"{Api}{Code(game)}/players/{Uri.EscapeDataString(playerName)}/server", cancellationToken)
            .ConfigureAwait(false) is { } s ? Normalize(s) : null;

    private async Task<T?> GetAsync<T>(string url, CancellationToken cancellationToken) where T : class
    {
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<T>(stream, Json, cancellationToken).ConfigureAwait(false);
    }

    public static BflistServer? Parse(string json) => JsonSerializer.Deserialize<BflistServer>(json, Json) is { } s ? Normalize(s) : null;

    private static BflistServer Normalize(BflistServer s) => s with
    {
        Name = s.Name ?? "",
        Guid = s.Guid ?? "",
        Players = s.Players ?? Array.Empty<BflistPlayer>(),
        Teams = s.Teams ?? Array.Empty<BflistTeam>(),
    };

    private sealed record ServerPage(List<BflistServer>? Servers, string? Cursor, bool? HasMore);
}
