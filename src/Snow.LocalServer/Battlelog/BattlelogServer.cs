using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;

namespace Snow.LocalServer.Battlelog;

public sealed class BattlelogServer : IDisposable
{
    private const string Cors = "https://battlelog.battlefield.com";

    private readonly Func<string, string, Task<bool>> _onLaunch;
    private readonly Func<(int Code, string Body)> _get4219;
    private readonly Func<bool> _onKillGame;
    private readonly Func<int, bool> _isPlaying;
    private readonly Func<int, Task<IReadOnlyList<BattlelogOffer>>> _offers;
    private readonly bool _verbose;
    private HttpListener? _listener;
    private string _last4219 = "";

    public BattlelogServer(Func<string, string, Task<bool>> onLaunch, Func<(int Code, string Body)> get4219,
        Func<bool> onKillGame, Func<int, bool> isPlaying, Func<int, Task<IReadOnlyList<BattlelogOffer>>> offers, bool verbose = false)
    {
        _onLaunch = onLaunch;
        _get4219 = get4219;
        _onKillGame = onKillGame;
        _isPlaying = isPlaying;
        _offers = offers;
        _verbose = verbose;
    }

    private void Log(string message) { if (_verbose) Console.Error.WriteLine(message); }

    private static readonly string[] ListenPrefixes = ["http://127.0.0.1:3215/", "http://127.0.0.1:4219/"];

    public void Start()
    {
        if (_listener is not null) return;
        var listener = new HttpListener { AuthenticationSchemes = AuthenticationSchemes.Anonymous };
        foreach (var prefix in ListenPrefixes) listener.Prefixes.Add(prefix);
        listener.Start();
        _listener = listener;
        _ = AcceptAsync(listener);
    }

    public void Stop()
    {
        try { _listener?.Stop(); }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { Log($"[serve] stop: {ex.Message}"); }
        _listener = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                Log($"[serve] listener stopped: {ex.Message}");
                return;
            }
            _ = ServeOneAsync(ctx);
        }
    }

    private async Task ServeOneAsync(HttpListenerContext ctx)
    {
        try
        {
            await HandleAsync(ctx).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Battlelog bridge: {ctx.Request.HttpMethod} {ctx.Request.Url?.AbsolutePath} failed: {ex.Message}");
            Reply(ctx, 500, "");
        }
    }

    public Func<string, IReadOnlyDictionary<string, string>, Task<(int Code, string Json)>>? SiteApi { get; set; }

    public Func<string, bool>? IsSiteOrigin { get; set; }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var onGameState = string.Equals(req.UserHostName, "127.0.0.1:4219", StringComparison.OrdinalIgnoreCase);

        if (!onGameState && req.Url?.AbsolutePath.StartsWith("/snow/", StringComparison.Ordinal) == true)
        {
            await HandleSiteAsync(ctx).ConfigureAwait(false);
            return;
        }

        if (req.HttpMethod == "GET")
        {
            if (onGameState)
            {
                var gurl = req.RawUrl ?? "";
                if (gurl == "/killgame")
                {
                    if (!IsBattlelogOrigin(req.Headers["Origin"]))
                    {
                        Log($"[serve] :4219 /killgame refused: origin {req.Headers["Origin"] ?? "none"}");
                        Reply(ctx, 403, "");
                        return;
                    }
                    var killed = false;
                    try { killed = _onKillGame(); }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { Log($"[serve] /killgame failed: {ex.Message}"); }
                    Log($"[serve] :4219 /killgame -> killed={killed}");
                    Reply(ctx, 200, "", withBattlelogCors: true);
                    return;
                }
                var (code, body) = _get4219();
                var isGone = body.Contains("GAMEISGONE", StringComparison.Ordinal);
                if (code == 200 && body == _last4219 && !isGone) { Reply(ctx, 502, "null"); return; }
                var changed = body != _last4219;
                if (code == 200) _last4219 = body;
                if (changed) Log($"[serve] :4219 -> HTTP {code} {(code == 200 ? body : "null")}");
                Reply(ctx, code, body, withBattlelogCors: code == 200);
                return;
            }

            var url = req.RawUrl ?? "/";
            if (url.StartsWith("/game/status?masterTitleId=", StringComparison.Ordinal))
            {
                var id = url["/game/status?masterTitleId=".Length..];
                var offers = int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var mt)
                    ? await _offers(mt).ConfigureAwait(false) : [];
                if (offers.Count == 0)
                {
                    Reply(ctx, 404, BattlelogOffer.NotFoundJson(id), withBattlelogCors: true);
                    return;
                }
                var playing = _isPlaying(mt);
                Log($"[serve] /game/status mt={id} -> {offers.Count} offers, playing={playing}");
                Reply(ctx, 200, BattlelogOffer.StatusJson(offers, playing), withBattlelogCors: true);
                return;
            }
            if (url == "/ping") { Reply(ctx, 200, "{\"resp\":\"pong\"}", withBattlelogCors: true); return; }
            if (url.StartsWith("/game/launch/status/", StringComparison.Ordinal)) { Reply(ctx, 200, "{\"status\":\"WAITING_FOR_LOGIN\"}", withBattlelogCors: true); return; }

            Reply(ctx, 200, "");
            return;
        }

        if (req.HttpMethod == "POST")
        {
            if (!IsBattlelogOrigin(req.Headers["Origin"]))
            {
                Reply(ctx, 403, "");
                return;
            }

            var q = req.QueryString;
            var ipAddrList = q["ipAddrList"];
            if (!string.IsNullOrWhiteSpace(ipAddrList)) { Reply(ctx, 200, await PingServersAsync(ipAddrList).ConfigureAwait(false), withBattlelogCors: true); return; }

            Log($"[serve] POST {req.UserHostName}{req.Url?.AbsolutePath} ?{string.Join("&", q.AllKeys)}");

            var offerIds = q["offerIds"];
            var cmdParams = q["cmdParams"] ?? "";
            if (!string.IsNullOrWhiteSpace(offerIds))
            {
                var launched = await _onLaunch(offerIds, cmdParams).ConfigureAwait(false);
                if (launched) _last4219 = "";
                Reply(ctx, launched ? 202 : 500, launched ? LaunchStatusJson : "", withBattlelogCors: true);
                return;
            }

            Reply(ctx, 200, "");
            return;
        }

        Reply(ctx, 200, "");
    }

    internal static bool IsBattlelogOrigin(string? origin) => string.Equals(origin, Cors, StringComparison.Ordinal);

    internal static async Task<string> PingServersAsync(string ipAddrList)
    {
        var ips = ipAddrList.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var tasks = ips.Select(async ip =>
        {
            long time = -1;
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(ip.Trim(), 1000).ConfigureAwait(false);
                if (reply.Status == IPStatus.Success) time = reply.RoundtripTime;
            }
            catch (Exception ex) when (ex is PingException or ArgumentException or InvalidOperationException) { }
            return new PingResult(ip, time);
        });
        return JsonSerializer.Serialize(await Task.WhenAll(tasks).ConfigureAwait(false), PingJson);
    }

    private async Task HandleSiteAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var origin = req.Headers["Origin"];
        var allowed = origin is not null && IsSiteOrigin?.Invoke(origin) == true;
        try
        {
            if (allowed)
            {
                ctx.Response.Headers.Add("Access-Control-Allow-Origin", origin);
                ctx.Response.Headers.Add("Vary", "Origin");
            }
            if (req.HttpMethod == "OPTIONS")
            {
                if (allowed)
                {
                    ctx.Response.Headers.Add("Access-Control-Allow-Methods", "GET");
                    if (req.Headers["Access-Control-Request-Private-Network"] == "true")
                        ctx.Response.Headers.Add("Access-Control-Allow-Private-Network", "true");
                    ctx.Response.Headers.Add("Access-Control-Max-Age", "600");
                }
                ctx.Response.StatusCode = allowed ? 204 : 403;
                ctx.Response.Close();
                return;
            }
            if (!allowed || req.HttpMethod != "GET" || SiteApi is null)
            {
                Log($"[serve] site request refused: {req.HttpMethod} {req.Url?.AbsolutePath} from {origin ?? "no origin"}");
                ctx.Response.StatusCode = 403;
                ctx.Response.Close();
                return;
            }
            var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in req.QueryString.AllKeys)
                if (key is not null && req.QueryString[key] is { } value) query[key] = value;
            var (code, json) = await SiteApi(req.Url!.AbsolutePath, query).ConfigureAwait(false);
            ctx.Response.StatusCode = code;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            var bytes = Encoding.UTF8.GetBytes(json);
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or InvalidOperationException)
        {
            try { ctx.Response.Abort(); }
            catch (ObjectDisposedException) { }
        }
    }

    private static void Reply(HttpListenerContext ctx, int status, string body, bool withBattlelogCors = false)
    {
        var response = ctx.Response;
        try
        {
            response.StatusCode = status;
            if (withBattlelogCors) response.Headers.Add("Access-Control-Allow-Origin", Cors);
            response.OutputStream.Write(Encoding.UTF8.GetBytes(body));
            response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or InvalidOperationException or ObjectDisposedException) { }
    }

    private sealed record PingResult(string Ip, long Time);

    private static readonly JsonSerializerOptions PingJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private const string LaunchStatusJson = "{\"statuslink\":\"http://127.0.0.1:3215/game/launch/status/snow\"}";
}
