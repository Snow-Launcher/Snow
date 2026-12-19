using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Snow.Core.Battlelog;

public sealed class BattlelogSession : IDisposable
{
    public const string Host = "https://battlelog.battlefield.com";
    private const string SsoRedirect = "https://battlelog.battlefield.com/sso/?tokentype=code";

    public HttpClient Http { get; }
    public string PostChecksum { get; }
    public string PersonaId { get; }
    public string? PersonaName { get; }
    public IReadOnlyList<string> Owned { get; }

    private BattlelogSession(HttpClient http, string postChecksum, string personaId, string? personaName, IReadOnlyList<string> owned)
    {
        Http = http;
        PostChecksum = postChecksum;
        PersonaId = personaId;
        PersonaName = personaName;
        Owned = owned;
    }

    public static async Task<BattlelogSession> CreateAsync(string eaAccessToken, CancellationToken cancellationToken)
    {
        var code = await GetBattlelogAuthCodeAsync(eaAccessToken, cancellationToken).ConfigureAwait(false);

        var cookies = new CookieContainer();
        var handler = new HttpClientHandler { CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = true };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0");

        using (await http.GetAsync($"{Host}/sso/?tokentype=code&code={Uri.EscapeDataString(code)}", cancellationToken)
                   .ConfigureAwait(false)) { }

        var sessionCookie = cookies.GetCookies(new Uri(Host))["beaker.session.id"];
        if (sessionCookie is null || string.IsNullOrEmpty(sessionCookie.Value))
        {
            http.Dispose();
            throw new InvalidOperationException("Battlelog SSO did not establish a session. The EA login may have expired.");
        }

        var page = await http.GetStringAsync($"{Host}/bf3/", cancellationToken).ConfigureAwait(false);
        var checksum = Match(page, "\"postChecksum\":\"([0-9a-f]+)\"");
        if (checksum is null)
        {
            http.Dispose();
            throw new InvalidOperationException("Signed in to Battlelog but could not read the session checksum.");
        }

        var (personaId, personaName) = await GetIdentityAsync(eaAccessToken, cancellationToken).ConfigureAwait(false);
        if (personaId is null)
        {
            http.Dispose();
            throw new InvalidOperationException("Signed in, but this EA account has no Battlefield (cem_ea_id) persona.");
        }

        return new BattlelogSession(http, checksum, personaId, personaName, BattlelogAccess.Owned(page));
    }

    public static async Task<string> BrowserSignInUrlAsync(string eaAccessToken, string section,
        CancellationToken cancellationToken, string? returnPath = null)
    {
        var code = await GetBattlelogAuthCodeAsync(eaAccessToken, cancellationToken).ConfigureAwait(false);
        return BrowserSignInUrl(section, code, returnPath);
    }

    public static string BrowserSignInUrl(string section, string code, string? returnPath = null) =>
        $"{Host}/{section}/sso/?tokentype=code" +
        (returnPath is { Length: > 0 } && returnPath.StartsWith('/') && !returnPath.StartsWith("//", StringComparison.Ordinal)
            ? $"&returnUrl={Uri.EscapeDataString(returnPath)}" : "") +
        $"&code={Uri.EscapeDataString(code)}";

    public static async Task<string> SignInUrlAsync(string eaAccessToken, string game, CancellationToken cancellationToken)
    {
        var code = await GetBattlelogAuthCodeAsync(eaAccessToken, cancellationToken).ConfigureAwait(false);
        return $"{Host}/sso/?tokentype=code&code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(game)}";
    }

    private static async Task<string> GetBattlelogAuthCodeAsync(string eaAccessToken, CancellationToken cancellationToken)
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0");

        var url = "https://accounts.ea.com/connect/auth"
                  + "?response_type=code"
                  + "&client_id=battlelog"
                  + "&redirect_uri=" + Uri.EscapeDataString(SsoRedirect)
                  + "&locale=en_US"
                  + "&access_token=" + Uri.EscapeDataString(eaAccessToken);

        using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        var location = response.Headers.Location?.ToString();
        if (location is null)
        {
            throw new InvalidOperationException(
                $"EA did not return a Battlelog authorization code (HTTP {(int)response.StatusCode}).");
        }

        var code = Match(location, "[?&]code=([^&]+)");
        if (code is null)
        {
            throw new InvalidOperationException("EA did not grant a Battlelog code; the EA login may need refreshing.");
        }
        return Uri.UnescapeDataString(code);
    }

    public static async Task<string> FetchPersonasRawAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://gateway.ea.com/proxy/identity/pids/me/personas");
        req.Headers.Add("Authorization", "Bearer " + accessToken);
        req.Headers.Add("X-Expand-Results", "true");
        using var res = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        return $"HTTP {(int)res.StatusCode}\n" + await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public static Task<(string? PersonaId, string? PersonaName)> GetPersonaAsync(string eaAccessToken, CancellationToken cancellationToken) =>
        GetIdentityAsync(eaAccessToken, cancellationToken);

    private static async Task<(string? PersonaId, string? PersonaName)> GetIdentityAsync(
        string accessToken, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://gateway.ea.com/proxy/identity/pids/me/personas");
        req.Headers.Add("Authorization", "Bearer " + accessToken);
        req.Headers.Add("X-Expand-Results", "true");

        using var res = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            return (null, null);
        }

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("personas", out var personas) ||
            !personas.TryGetProperty("persona", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        foreach (var p in list.EnumerateArray())
        {
            if (p.TryGetProperty("namespaceName", out var ns) && ns.GetString() == "cem_ea_id")
            {
                var id = p.TryGetProperty("personaId", out var pid) ? pid.ToString() : null;
                var name = p.TryGetProperty("displayName", out var dn) ? dn.GetString() : null;
                return (id, name);
            }
        }
        return (null, null);
    }

    private static string? Match(string text, string pattern)
    {
        var m = Regex.Match(text, pattern);
        return m.Success ? m.Groups[1].Value : null;
    }

    public Task<string> GetAjaxAsync(string path, CancellationToken cancellationToken) => GetJsonAsync(path, true, cancellationToken);

    public Task<string> GetXhrAsync(string path, CancellationToken cancellationToken) => GetJsonAsync(path, false, cancellationToken);

    public async Task<string?> LoginTokenAsync(string section, CancellationToken cancellationToken) =>
        ReadLoginToken(await GetAjaxAsync($"/{section}/launcher/token/1/{PersonaId}", cancellationToken).ConfigureAwait(false));

    internal static string? ReadLoginToken(string answer)
    {
        var json = Regex.Replace(answer.Trim(), @"^[\w$.]*\(\s*|\s*\)\s*;?$", "");
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                   && data.TryGetProperty("encryptedToken", out var token) && token.GetString() is { Length: > 0 } value ? value : null;
        }
        catch (JsonException) { return null; }
    }

    private async Task<string> GetJsonAsync(string path, bool navigation, CancellationToken cancellationToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Host + path);
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        if (navigation) req.Headers.Add("X-AjaxNavigation", "1");
        req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        using var res = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        return await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> OwnFeedAsync(CancellationToken cancellationToken)
    {
        var feed = await GetXhrAsync($"/bf3/feed/profileevents/{_userId ?? "0"}/", cancellationToken).ConfigureAwait(false);
        var user = SignedInUser(feed);
        if (user is null || user == _userId) return user is null ? null : feed;
        _userId = user;
        return await GetXhrAsync($"/bf3/feed/profileevents/{user}/", cancellationToken).ConfigureAwait(false);
    }

    private string? _userId;

    internal static string? SignedInUser(string feed) =>
        Match(feed, "\"sessionUserId\":\"?([0-9]+)") is { } id && id != "0" ? id : null;

    public void Dispose() => Http.Dispose();
}
