using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Snow.Content.Servers;

public sealed record SpartaServer(
    string GameId, string Guid, string Name, string? Description, string? Region, string? Country, bool Ranked,
    int Players, int MaxPlayers, int Queue, int QueueSlots, int Spectators, int SpectatorSlots,
    string? Map, string? MapLabel, string? Mode, bool Password, bool Official, int? TickRate, string? Preset);

public sealed record SpartaRotationEntry(string Map, string? Mode);

public sealed record SpartaSetting(string Section, string Name, string Value);

public sealed record SpartaServerDetails(
    SpartaServer Server, IReadOnlyList<SpartaRotationEntry> Rotation, IReadOnlyList<SpartaSetting> Settings, bool FairFight, bool PunkBuster);

public sealed class SpartaGatewayException(string message) : Exception(message);

public sealed record SpartaGame(string Code, string Endpoint)
{
    public static readonly SpartaGame Bf1 = new("tunguska", "https://sparta-gw.battlelog.com/jsonrpc/pc/api");
    public static readonly SpartaGame Bfv = new("casablanca", "https://sparta-gw-bfv.battlelog.com/jsonrpc/pc/api");
}

public sealed class SpartaGateway
{
    public const string ClientId = "sparta-backend-as-user-pc";

    private const int MaxPerRequest = 200;
    private static readonly string[] FreeSlotFilters = ["none", "oneToFive", "sixToTen", "tenPlus"];

    private static readonly Lazy<HttpClient> Shared = new(() =>
    {
        var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Snow/1.0 (+https://github.com/Snow-Launcher/Snow)");
        return http;
    });

    private readonly SpartaGame _game;
    private readonly Func<CancellationToken, Task<string?>> _authCode;
    private readonly HttpClient _http;
    private readonly object _signIn = new();
    private Task<string>? _session;

    public SpartaGateway(SpartaGame game, Func<CancellationToken, Task<string?>> authCode, HttpClient? http = null)
    {
        _game = game;
        _authCode = authCode;
        _http = http ?? Shared.Value;
    }

    public async Task<IReadOnlyList<SpartaServer>> ListPopulatedAsync(CancellationToken cancellationToken = default)
    {
        var all = await SearchAsync(FreeSlotFilters, cancellationToken).ConfigureAwait(false);
        if (!all.HasMore) return all.Servers;
        var merged = all.Servers.ToDictionary(s => s.Guid, StringComparer.OrdinalIgnoreCase);
        foreach (var filter in FreeSlotFilters)
            foreach (var s in (await SearchAsync([filter], cancellationToken).ConfigureAwait(false)).Servers)
                merged.TryAdd(s.Guid, s);
        return merged.Values.ToList();
    }

    public async Task<SpartaServerDetails?> GetDetailsAsync(string gameId, CancellationToken cancellationToken = default) =>
        ReadDetails(await CallAsync("GameServer.getServerDetails", new JsonObject { ["game"] = _game.Code, ["gameId"] = gameId }, cancellationToken)
            .ConfigureAwait(false));

    private async Task<(IReadOnlyList<SpartaServer> Servers, bool HasMore)> SearchAsync(IEnumerable<string> freeSlots,
        CancellationToken cancellationToken)
    {
        var slots = new JsonObject();
        foreach (var key in freeSlots) slots[key] = "on";
        var filter = new JsonObject { ["version"] = 6, ["slots"] = slots };
        var result = await CallAsync("GameServer.searchServers",
            new JsonObject { ["filterJson"] = filter.ToJsonString(), ["game"] = _game.Code, ["limit"] = MaxPerRequest }, cancellationToken).ConfigureAwait(false);
        return ReadSearch(result);
    }

    internal static (IReadOnlyList<SpartaServer> Servers, bool HasMore) ReadSearch(JsonNode? result) =>
        (result?["gameservers"] is JsonArray list ? list.OfType<JsonObject>().Select(ReadServer).OfType<SpartaServer>().ToList() : [],
         Bool(result?["hasMoreResults"]));

    internal static SpartaServer? ReadServer(JsonObject s)
    {
        if (Text(s["gameId"]) is not { } gameId) return null;
        var guid = Text(s["guid"]) ?? gameId;
        var slots = s["slots"];
        return new SpartaServer(gameId, guid, Text(s["name"]) ?? "", Text(s["description"]), Text(s["region"]), Text(s["country"]),
            Bool(s["ranked"]),
            Number(slots?["Soldier"]?["current"]), Number(slots?["Soldier"]?["max"]),
            Number(slots?["Queue"]?["current"]), Number(slots?["Queue"]?["max"]),
            Number(slots?["Spectator"]?["current"]), Number(slots?["Spectator"]?["max"]),
            Text(s["mapName"]), Text(s["mapNamePretty"]), Pretty(Text(s["mapModePretty"])) ?? Text(s["mapMode"]),
            Bool(s["passwordProtected"]), string.Equals(Text(s["serverType"]), "OFFICIAL", StringComparison.OrdinalIgnoreCase),
            Number(s["tickRate"]) is > 0 and var tick ? tick : null, Text(s["preset"]));
    }

    internal static SpartaServerDetails? ReadDetails(JsonNode? result)
    {
        if (result is not JsonObject root || ReadServer(root) is not { } server) return null;
        var rotation = root["rotation"] is JsonArray maps
            ? maps.OfType<JsonObject>().Where(m => Text(m["mapPrettyName"]) is not null)
                .Select(m => new SpartaRotationEntry(Text(m["mapPrettyName"])!, Pretty(Text(m["modePrettyName"])))).ToList()
            : [];
        var settings = new List<SpartaSetting>();
        if (root["settings"] is JsonObject sections)
            foreach (var (section, values) in sections)
                if (values is JsonObject named)
                    foreach (var (name, value) in named)
                        if (Text(value) is { } v) settings.Add(new SpartaSetting(section, name, v));
        return new SpartaServerDetails(server, rotation, settings, Bool(root["fairfightEnabled"]), Bool(root["punkbusterEnabled"]));
    }

    public static string? Pretty(string? upper) =>
        upper is not { Length: > 0 } ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(upper.ToLowerInvariant());

    private async Task<JsonNode?> CallAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        var session = await SessionAsync(null, cancellationToken).ConfigureAwait(false);
        try
        {
            return await RequestAsync(method, parameters, session, cancellationToken).ConfigureAwait(false);
        }
        catch (SpartaGatewayException)
        {
            session = await SessionAsync(session, cancellationToken).ConfigureAwait(false);
            return await RequestAsync(method, parameters.DeepClone().AsObject(), session, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<string> SessionAsync(string? rejected, CancellationToken cancellationToken)
    {
        lock (_signIn)
        {
            var current = _session;
            if (current is { IsCompleted: false } || (current is { IsCompletedSuccessfully: true } && current.Result != rejected))
                return current.WaitAsync(cancellationToken);
            _session = SignInAsync();
            return _session.WaitAsync(cancellationToken);
        }
    }

    private async Task<string> SignInAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var code = await _authCode(timeout.Token).ConfigureAwait(false);
        if (string.IsNullOrEmpty(code)) throw new SpartaGatewayException("EA gave no sign-in code for the Battlefield service");
        var result = await RequestAsync("Authentication.getEnvIdViaAuthCode",
            new JsonObject { ["authCode"] = code, ["locale"] = "en-us" }, null, timeout.Token).ConfigureAwait(false);
        return Text(result?["sessionId"]) ?? throw new SpartaGatewayException("The Battlefield service gave no session");
    }

    private async Task<JsonNode?> RequestAsync(string method, JsonObject parameters, string? session, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_game.Endpoint}?{method}")
        {
            Content = JsonContent.Create(new JsonObject
            {
                ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters, ["id"] = Guid.NewGuid().ToString(),
            }),
        };
        if (session is not null) request.Headers.Add("X-GatewaySession", session);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        JsonNode? reply;
        try { reply = JsonNode.Parse(text); }
        catch (JsonException) { reply = null; }
        if (reply?["error"] is JsonObject error)
            throw new SpartaGatewayException($"{method}: {Text(error["message"]) ?? "error"} ({Text(error["code"]) ?? "?"})");
        if (!response.IsSuccessStatusCode || reply is null)
            throw new HttpRequestException($"{method}: HTTP {(int)response.StatusCode}", null, response.StatusCode);
        return reply["result"];
    }

    private static string? Text(JsonNode? node) => node is JsonValue v
        ? v.TryGetValue<string>(out var s) ? (s.Length > 0 ? s : null)
        : v.TryGetValue<long>(out var n) ? n.ToString(CultureInfo.InvariantCulture)
        : v.TryGetValue<double>(out var d) ? d.ToString(CultureInfo.InvariantCulture)
        : v.TryGetValue<bool>(out var b) ? (b ? "true" : "false") : null
        : null;

    private static int Number(JsonNode? node) => node is JsonValue v
        ? v.TryGetValue<int>(out var n) ? n
        : v.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0
        : 0;

    private static bool Bool(JsonNode? node) => node is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<string>(out var s) && s == "true");
}
