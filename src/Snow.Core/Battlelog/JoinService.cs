using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Snow.Core.Battlelog.BattlelogJson;

namespace Snow.Core.Battlelog;

public enum JoinStatus
{
    Launched,
    Queued,
    AlreadyOnServer,
    WrongPassword,
    PasswordRequired,
    ServerFull,
    ServerOffline,
    Banned,
    Failed,
}

public sealed record JoinOutcome(JoinStatus Status, string Message, string? ServerName = null);

public sealed record JoinTarget(string GameId, string? Name, bool HasPassword);

internal sealed class BattlelogRequestException(string message, string? reason) : InvalidOperationException(message)
{
    public string? Reason { get; } = reason;
}

public sealed class JoinService
{
    private const int Pc = 1, Mp = 1;
    private const string UnknownServer = "SERVER_INFO_NOT_FOUND";

    private static readonly Dictionary<string, int> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["soldier"] = 1, ["commander"] = 2, ["spectator"] = 4,
    };

    private readonly BattlelogSession _session;
    private readonly string _section;

    public JoinService(BattlelogSession session, string section)
    {
        _session = session;
        _section = section;
    }

    public async Task<JoinOutcome> JoinAsync(
        string serverGuid, string? password, string role,
        Func<string, CancellationToken, Task> launch, CancellationToken cancellationToken,
        string? friendPersonaId = null, bool gameRunning = false, IProgress<string>? progress = null,
        Func<CancellationToken, Task<JoinTarget?>>? findElsewhere = null)
    {
        var roleName = Roles.ContainsKey(role) ? role.ToLowerInvariant() : "soldier";
        var roleNum = Roles.GetValueOrDefault(roleName, 1);
        var host = BattlelogSession.Host;
        var http = _session.Http;

        _queueServerGuid = serverGuid;
        if (await FindTargetAsync(http, $"{host}/{_section}/servers/show/pc/{serverGuid}/x/?json=1&join=true", findElsewhere, cancellationToken)
            is not var (gameId, serverName, hasPassword))
            return new JoinOutcome(JoinStatus.Failed, "Battlelog doesn't know this server, and EA's server list doesn't have it right now. Try another server, or this one later.");

        if (!string.IsNullOrEmpty(password))
        {
            var vr = await http.SendAsync(Ajax(HttpMethod.Post, $"{host}/{_section}/launcher/verifypassword/{serverGuid}",
                new StringContent(JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["post-check-sum"] = _session.PostChecksum, ["password"] = password,
                }), Encoding.UTF8, "application/json")), cancellationToken);
            if (!vr.IsSuccessStatusCode)
            {
                return new JoinOutcome(JoinStatus.WrongPassword, "The server password is wrong.", serverName);
            }
        }
        else if (hasPassword)
        {
            return new JoinOutcome(JoinStatus.PasswordRequired, "This server needs a password. Pass --pw <password>.", serverName);
        }

        var baseCmd = await CommandLineAsync(http, host, cancellationToken);
        if (baseCmd is null)
            return new JoinOutcome(JoinStatus.Failed, "Battlelog didn't send the game's start settings. Try again in a moment; if it keeps happening, sign in to Battlelog again.", serverName);

        var (reserve, rBody) = await ReserveAsync(gameId, roleNum, friendPersonaId, cancellationToken);
        if (!reserve.IsSuccessStatusCode && !gameRunning &&
            TryMessage(rBody) is "ALREADY_GAME_MEMBER" or "RESERVATION_ALREADY_EXIST" or "ALREADY_IN_QUEUE")
        {
            await LeaveAsync(gameId, cancellationToken);
            await Task.Delay(2000, cancellationToken);
            (reserve, rBody) = await ReserveAsync(gameId, roleNum, friendPersonaId, cancellationToken);
        }
        if (!reserve.IsSuccessStatusCode)
        {
            var msg = TryMessage(rBody);
            return msg switch
            {
                "ALREADY_GAME_MEMBER" => new JoinOutcome(JoinStatus.AlreadyOnServer, "You are already on this server.", serverName),
                "GAME_FULL" => new JoinOutcome(JoinStatus.ServerFull, "The server is full.", serverName),
                "QUEUE_FULL" => new JoinOutcome(JoinStatus.ServerFull, "The server queue is full.", serverName),
                "SERVER_OFFLINE" => new JoinOutcome(JoinStatus.ServerOffline, "The server is offline.", serverName),
                "PLAYER_BANNED" => new JoinOutcome(JoinStatus.Banned, "You are banned from this server.", serverName),
                _ => new JoinOutcome(JoinStatus.Failed, $"Reservation failed: {msg ?? $"HTTP {(int)reserve.StatusCode}"}.", serverName),
            };
        }

        var reservation = JsonDocument.Parse(rBody).RootElement.GetProperty("data");
        var joinState = Str(reservation, "joinState");
        if (joinState == "IN_QUEUE")
        {
            if (Str(reservation, "slot") is { } slot && int.TryParse(slot, out var place) && place > 0)
                progress?.Report($"In the server queue: position {place}.");
            var turn = await WaitInQueueAsync(gameId, progress, cancellationToken);
            if (turn is not null) return new JoinOutcome(JoinStatus.Failed, turn, serverName);
        }
        else if (joinState != "JOINED_GAME" && joinState != "GROUP_PARTIALLY_JOINED")
        {
            return new JoinOutcome(JoinStatus.Failed, $"Not joined (state: {joinState}).", serverName);
        }

        var token = await GetJsonAsync(http, $"{host}/{_section}/launcher/token/{Pc}/{_session.PersonaId}", cancellationToken);
        var tok = token.TryGetProperty("data", out var td) ? td : token;
        var authCode = Str(tok, "authCode");
        var encryptedToken = Str(tok, "encryptedToken");

        var p = new Dictionary<string, string> { ["gameid"] = gameId };
        if (roleName == "spectator") p["isspectator"] = "true";
        else p["role"] = roleName;
        p["putinsquad"] = "true";
        if (InvitePersona(reservation) is { } invite)
        {
            p["invitepersonaid"] = invite.Id;
            p["invitepersonaname"] = invite.Name;
        }
        p["personaref"] = _session.PersonaId;
        p["levelmode"] = "mp";
        if (!string.IsNullOrEmpty(password)) p["password"] = password;
        if (encryptedToken != null) p["logintoken"] = encryptedToken;

        var xml = "<data " + string.Join(" ", p.Select(kv => $"{kv.Key}=\"{Esc(kv.Value)}\"")) + "></data>";
        var cmd = baseCmd
                  + (authCode != null ? " -AuthCode " + authCode : "")
                  + " -requestState State_ClaimReservation"
                  + " -requestStateParams \"" + xml.Replace("\"", "\\\"") + "\"";

        await launch(cmd, cancellationToken);
        return new JoinOutcome(JoinStatus.Launched, "Reserved a slot; launching.", serverName);
    }

    internal static async Task<JoinTarget?> FindTargetAsync(HttpClient http, string showUrl,
        Func<CancellationToken, Task<JoinTarget?>>? findElsewhere, CancellationToken cancellationToken)
    {
        try
        {
            var show = await GetJsonAsync(http, showUrl, cancellationToken).ConfigureAwait(false);
            var server = show.GetProperty("data").TryGetProperty("server", out var s) ? s : show.GetProperty("data");
            return new JoinTarget(Str(server, "gameId") ?? throw new InvalidOperationException("Server info had no game id."),
                Str(server, "name"), IsTruthy(server, "hasPassword"));
        }
        catch (BattlelogRequestException ex)
        {
            if (findElsewhere is not null && await findElsewhere(cancellationToken).ConfigureAwait(false) is { } found) return found;
            if (ex.Reason == UnknownServer) return null;
            throw;
        }
    }

    internal static (string Id, string Name)? InvitePersona(JsonElement reservation)
    {
        if (!reservation.TryGetProperty("invitePersona", out var invite) || invite.ValueKind != JsonValueKind.Object) return null;
        var id = invite.TryGetProperty("personaId", out var i) ? i.ValueKind == JsonValueKind.String ? i.GetString() : i.GetRawText() : null;
        var name = invite.TryGetProperty("personaName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return id is { Length: > 0 } && long.TryParse(id, out _) && name is { Length: > 0 } ? (id, name) : null;
    }

    public static readonly IReadOnlyList<(string Id, string Name)> CoopMissions = new[]
    {
        ("COOP_007", "Operation Exodus"), ("COOP_006", "Fire from the Sky"), ("COOP_009", "Exfiltration"),
        ("COOP_002", "Hit and Run"), ("COOP_003", "Drop 'em Like Liquid"), ("COOP_010", "The Eleventh Hour"),
    };

    public Task<string> CampaignCommandAsync(CancellationToken cancellationToken) =>
        StateCommandAsync("2", "State_ResumeCampaign", "sp", new Dictionary<string, string>(), cancellationToken);

    public async Task<(string CommandLine, string Mission, string Difficulty)> CoopCommandAsync(
        string mission, string difficulty, CancellationToken cancellationToken)
    {
        var host = BattlelogSession.Host;
        using var start = await _session.Http.SendAsync(Ajax(HttpMethod.Post, $"{host}/{_section}/coop/startPublic/{mission}/{difficulty}/",
            new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["post-check-sum"] = _session.PostChecksum }),
                Encoding.UTF8, "application/json")), cancellationToken);
        var body = await start.Content.ReadAsStringAsync(cancellationToken);
        JsonElement root;
        try { root = JsonDocument.Parse(body).RootElement; }
        catch (JsonException) { throw new InvalidOperationException($"Battlelog didn't start co-op (HTTP {(int)start.StatusCode})."); }
        if (Str(root, "message") != "OK") throw new InvalidOperationException($"Battlelog refused co-op ({Str(root, "message") ?? "no reason"}).");
        var data = root.TryGetProperty("data", out var d) ? d : root;
        mission = Str(data, "level") ?? mission;
        difficulty = Str(data, "difficulty") ?? difficulty;

        var unlocked = "";
        try
        {
            var u = await GetJsonAsync(_session.Http, $"{host}/{_section}/coop/unlockedmissions/{_session.PersonaId}", cancellationToken);
            unlocked = (u.TryGetProperty("data", out var ud) ? Str(ud, "unlockedMissions") : null) ?? "";
        }
        catch (InvalidOperationException) { }

        var cmd = await StateCommandAsync("4", "State_MatchmakeCoOp", "coop",
            new Dictionary<string, string> { ["mission"] = mission, ["difficulty"] = difficulty, ["unlockedmissions"] = UnlockedAt(unlocked, difficulty) },
            cancellationToken);
        return (cmd, mission, difficulty);
    }

    internal static string UnlockedAt(string unlocked, string difficulty) =>
        string.Join(";", unlocked.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split(':', 2))
            .Where(parts => parts.Length == 2 && parts[1].Split(',').Contains(difficulty, StringComparer.OrdinalIgnoreCase))
            .Select(parts => $"{parts[0]}:{difficulty}"));

    public static string ShortenCoopCommand(string commandLine)
    {
        const string Quote = "(\\\\\"|&quot;|\")";
        var difficulty = Regex.Match(commandLine, $"difficulty={Quote}(\\w+)\\1");
        if (!difficulty.Success) return commandLine;
        return Regex.Replace(commandLine, $"unlockedmissions={Quote}(.*?)\\1",
            m => $"unlockedmissions={m.Groups[1].Value}{UnlockedAt(m.Groups[2].Value, difficulty.Groups[2].Value)}{m.Groups[1].Value}");
    }

    private async Task<string> StateCommandAsync(string gameType, string state, string levelMode,
        Dictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        var host = BattlelogSession.Host;
        var settings = await GetJsonAsync(_session.Http, $"{host}/{_section}/launcher/settings/", cancellationToken);
        var sdata = settings.TryGetProperty("data", out var sd) ? sd : settings;
        var baseCmd = sdata.GetProperty("commandLine").TryGetProperty(gameType, out var c) ? c.GetString() ?? "" : "";
        if (baseCmd.Length == 0) throw new InvalidOperationException("Battlelog has no command line for this game mode.");
        var token = await GetJsonAsync(_session.Http, $"{host}/{_section}/launcher/token/{Pc}/{_session.PersonaId}", cancellationToken);
        if (Str(token, "message") == "MISSING_TFA_AUTH") throw new InvalidOperationException("EA wants two-step verification; sign in again (snow login).");
        var tok = token.TryGetProperty("data", out var td) ? td : token;

        parameters["personaref"] = _session.PersonaId;
        parameters["levelmode"] = levelMode;
        if (Str(tok, "encryptedToken") is { } loginToken) parameters["logintoken"] = loginToken;
        var xml = "<data " + string.Join(" ", parameters.Where(kv => kv.Value.Length > 0).Select(kv => $"{kv.Key}=\"{Esc(kv.Value)}\"")) + "></data>";
        return baseCmd
               + (Str(tok, "authCode") is { } authCode ? " -AuthCode " + authCode : "")
               + " -requestState " + state
               + " -requestStateParams \"" + xml.Replace("\"", "\\\"") + "\"";
    }

    private async Task<(HttpResponseMessage Response, string Body)> ReserveAsync(
        string gameId, int roleNum, string? friendPersonaId, CancellationToken cancellationToken)
    {
        var url = $"{BattlelogSession.Host}/{_section}/launcher/reserveslotbygameid/{Pc}/{_session.PersonaId}/{gameId}/{roleNum}/" +
                  $"{Guid.NewGuid()}/{(string.IsNullOrEmpty(friendPersonaId) ? "0" : friendPersonaId)}";
        var response = await _session.Http.SendAsync(Ajax(HttpMethod.Post, url, ChecksumForm()), cancellationToken);
        return (response, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private string? _queueServerGuid;

    private async Task<int?> QueueCountAsync(CancellationToken cancellationToken)
    {
        if (_queueServerGuid is null) return null;
        try
        {
            var show = await GetJsonAsync(_session.Http, $"{BattlelogSession.Host}/{_section}/servers/show/pc/{_queueServerGuid}/x/?json=1", cancellationToken);
            var server = show.GetProperty("data").TryGetProperty("server", out var s) ? s : show.GetProperty("data");
            return server.TryGetProperty("slots", out var slots) && slots.ValueKind == JsonValueKind.Object &&
                   slots.TryGetProperty("1", out var queue) && queue.ValueKind == JsonValueKind.Object &&
                   queue.TryGetProperty("current", out var current) && current.TryGetInt32(out var count) ? count : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException ||
                                   (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public async Task LeaveAsync(string gameId, CancellationToken cancellationToken)
    {
        using var response = await _session.Http.SendAsync(Ajax(HttpMethod.Post,
            $"{BattlelogSession.Host}/{_section}/launcher/mpleavegameserver/{Pc}/{_session.PersonaId}/{gameId}", ChecksumForm()),
            cancellationToken);
    }

    private async Task<string?> WaitInQueueAsync(string gameId, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var giveUp = DateTime.UtcNow.AddMinutes(30);
        var lastHeard = DateTime.UtcNow;
        string? lastQueueMessage = null;
        int? waiting = null;
        var round = 0;
        try
        {
            while (DateTime.UtcNow < giveUp)
            {
                using var response = await _session.Http.SendAsync(Ajax(HttpMethod.Post,
                    $"{BattlelogSession.Host}/{_section}/launcher/fetchQueueStatus/{Pc}/{_session.PersonaId}/{gameId}", ChecksumForm()),
                    cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                JsonElement root;
                try { root = JsonDocument.Parse(body).RootElement; } catch (JsonException) { root = default; }
                switch (Str(root, "message"))
                {
                    case "JOINING":
                        return null;
                    case "POSITION":
                        lastHeard = DateTime.UtcNow;
                        var position = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? Str(d, "queuePosition") : null;
                        if (round++ % 2 == 0) waiting = await QueueCountAsync(cancellationToken) ?? waiting;
                        var message = position is null ? "Waiting in the server queue ..."
                            : waiting is { } all && int.TryParse(position, out var place) && all >= place ? $"In the server queue: position {position} of {all}."
                            : $"In the server queue: position {position}.";
                        if (message != lastQueueMessage) progress?.Report(message);
                        lastQueueMessage = message;
                        break;
                    default:
                        if (lastQueueMessage is null) { progress?.Report("Waiting in the server queue ..."); lastQueueMessage = ""; }
                        if (DateTime.UtcNow - lastHeard > TimeSpan.FromMinutes(3))
                        {
                            await LeaveAsync(gameId, CancellationToken.None);
                            return "Battlelog stopped telling our place in the queue; join again.";
                        }
                        break;
                }
                await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            }
            await LeaveAsync(gameId, CancellationToken.None);
            return "Waited 30 minutes in the queue; gave up.";
        }
        catch (OperationCanceledException)
        {
            await LeaveAsync(gameId, CancellationToken.None);
            progress?.Report("Left the server queue (the join was cancelled).");
            throw;
        }
    }

    internal static bool Transient(System.Net.HttpStatusCode code) =>
        (int)code == 422 || (int)code == 429 || (int)code >= 500;

    private StringContent ChecksumForm() =>
        new("post-check-sum=" + Uri.EscapeDataString(_session.PostChecksum), Encoding.UTF8, "application/x-www-form-urlencoded");

    private static async Task<JsonElement> GetJsonAsync(HttpClient http, string url, CancellationToken cancellationToken)
    {
        HttpResponseMessage res;
        string text;
        for (var attempt = 1; ; attempt++)
        {
            res = await http.SendAsync(Ajax(HttpMethod.Get, url), cancellationToken).ConfigureAwait(false);
            text = (await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Trim();
            if (res.IsSuccessStatusCode || attempt == 3 || !Transient(res.StatusCode) || TryMessage(text) == UnknownServer) break;
            res.Dispose();
            await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
        }
        if (!res.IsSuccessStatusCode)
        {
            var reason = TryMessage(text);
            throw new BattlelogRequestException($"Battlelog request failed (HTTP {(int)res.StatusCode}{(reason is null ? "" : $", {reason}")}).", reason);
        }
        foreach (var candidate in new[] { text, Regex.Replace(text, @"^[\w$.]*\(\s*|\s*\)\s*;?$", "") })
        {
            try { return JsonDocument.Parse(candidate).RootElement; } catch (JsonException) { }
        }
        throw new InvalidOperationException("Battlelog returned an unexpected (non-JSON) response.");
    }

    private static HttpRequestMessage Ajax(HttpMethod method, string url, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, url) { Content = content };
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        req.Headers.Add("X-AjaxNavigation", "1");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    private async Task<string?> CommandLineAsync(HttpClient http, string host, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var settings = await GetJsonAsync(http, $"{host}/{_section}/launcher/settings/", cancellationToken).ConfigureAwait(false);
            if (CommandLine(settings) is { } line) return line;
            if (attempt == 1) await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
        }
        return null;
    }

    internal static string? CommandLine(JsonElement settings)
    {
        var data = settings.ValueKind == JsonValueKind.Object && settings.TryGetProperty("data", out var d) ? d : settings;
        return data.ValueKind == JsonValueKind.Object && data.TryGetProperty("commandLine", out var lines) && lines.ValueKind == JsonValueKind.Object
            && lines.TryGetProperty(Mp.ToString(CultureInfo.InvariantCulture), out var line) && line.ValueKind == JsonValueKind.String
            ? line.GetString() ?? ""
            : null;
    }

    private static string? TryMessage(string body)
    {
        try { return Str(JsonDocument.Parse(body).RootElement, "message"); }
        catch (JsonException) { return null; }
    }

    private static string Esc(string v) =>
        v.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");

    private static bool IsTruthy(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v))
        {
            return false;
        }
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => v.TryGetInt64(out var n) && n != 0,
            JsonValueKind.String => v.GetString() is "1" or "true",
            _ => false,
        };
    }
}
