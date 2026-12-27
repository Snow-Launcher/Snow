using System.Collections.Concurrent;
using System.Text.Json;
using Snow.Content.Servers;

namespace Snow.App;

public sealed class SiteApi(SnowSession session, ServerBrowser browser, ISettingsStore settingsStore)
{
    public const string BattlelogOrigin = "https://battlelog.battlefield.com";

    private static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, (DateTime At, Task<ServerListResult> List)> _lists = new();

    public bool AllowsOrigin(string origin) => IsAllowedOrigin(origin, settingsStore.Load().SiteOrigin);

    public static bool IsAllowedOrigin(string origin, string? siteOrigin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttp && uri.Host is "127.0.0.1" or "localhost") return true;
        if (string.Equals(origin.TrimEnd('/'), BattlelogOrigin, StringComparison.OrdinalIgnoreCase)) return true;
        var site = siteOrigin ?? SnowSettings.DefaultSiteOrigin;
        return string.Equals(origin.TrimEnd('/'), site.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    public async Task<(int Code, string Json)> HandleAsync(string path, IReadOnlyDictionary<string, string> query)
    {
        try
        {
            switch (path.TrimEnd('/'))
            {
                case "/snow/status":
                    var account = await session.GetAccountAsync().ConfigureAwait(false);
                    return (200, Serialize(new { snow = SelfUpdate.CurrentText, signedIn = account is not null }));

                case "/snow/servers" when Game(query) is { } game:
                    var list = await ListAsync(game).ConfigureAwait(false);
                    return (200, Serialize(new
                    {
                        game,
                        servers = list.Servers.Select(s => new
                        {
                            guid = s.Id, name = s.DisplayName, players = s.Players, maxPlayers = s.MaxPlayers, bots = s.Bots, queue = s.Queue,
                            map = s.Map, mapLabel = s.MapLabel, mode = s.Mode, modeLabel = s.ModeLabel, password = s.Password,
                            region = s.Region, country = s.Country,
                            sources = s.Sources.ToString().ToLowerInvariant(),
                        }),
                        problems = list.Problems,
                    }));

                case "/snow/server" when Game(query) is { } game && query.TryGetValue("guid", out var guid):
                    var known = (await ListAsync(game).ConfigureAwait(false)).Servers;
                    if (known.FirstOrDefault(s => string.Equals(s.Id, guid, StringComparison.OrdinalIgnoreCase)) is not { } server)
                        return (404, Serialize(new { error = "No such server in the list." }));
                    var details = await browser.GetDetailsAsync(server, known, null).ConfigureAwait(false);
                    return (200, Serialize(new
                    {
                        guid = server.Id, name = server.DisplayName, description = details.Description, message = details.Message,
                        rotation = details.Rotation.Select(r => new { map = r.Map, mode = r.Mode }),
                        players = details.Players.Select(p => new
                        {
                            name = p.Name, team = p.Team, squad = p.Squad, score = p.Score, kills = p.Kills, deaths = p.Deaths,
                            ping = p.Ping, rank = p.Rank, bot = p.Bot,
                            role = p.State switch
                            {
                                PlayerState.Spectating => "spectator", PlayerState.Commander => "commander", PlayerState.Joining => "joining",
                                PlayerState.Reserved => "reserved", PlayerState.Queued => "queued", _ => "player",
                            },
                        }),
                    }));

                case "/snow/scoreboard" when query.TryGetValue("guid", out var guid)
                                             && query.TryGetValue("gameId", out var gameIdText)
                                             && ulong.TryParse(gameIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var gameId):
                    var listed = (await ListAsync("bf3").ConfigureAwait(false)).Servers
                        .FirstOrDefault(s => string.Equals(s.Id, guid, StringComparison.OrdinalIgnoreCase));
                    if (listed is null || !System.Net.IPAddress.TryParse(listed.Ip, out var address) || listed.Port is <= 0 or > 65535)
                        return (404, Serialize(new { status = "NOT_SUPPORTED", error = "No BF3 server with that guid and an address in the list." }));
                    var live = await Bf3ServerQuery.QueryAsync(new System.Net.IPEndPoint(address, listed.Port), gameId).ConfigureAwait(false);
                    return live is null
                        ? (200, Serialize(new { status = "ERROR_SELECT_FAILED_OR_TIMEDOUT" }))
                        : (200, live.ToJsonString());

                default:
                    return (400, Serialize(new { error = "Ask /snow/status, /snow/servers?game=bf3|bf4|bfh|bf1|bfv|vu, /snow/server?game=&guid= or /snow/scoreboard?guid=&gameId=." }));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or FormatException)
        {
            return (502, Serialize(new { error = ex.Message }));
        }
    }

    private Task<ServerListResult> ListAsync(string game)
    {
        var now = DateTime.UtcNow;
        var entry = _lists.AddOrUpdate(game,
            _ => (now, browser.ListAsync(game)),
            (_, old) => now - old.At < KeepFor && !old.List.IsFaulted ? old : (now, browser.ListAsync(game)));
        return entry.List;
    }

    private static string? Game(IReadOnlyDictionary<string, string> query) =>
        query.TryGetValue("game", out var g) && ServerBrowser.Games.Contains(g.ToLowerInvariant()) ? g.ToLowerInvariant() : null;

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);
}
