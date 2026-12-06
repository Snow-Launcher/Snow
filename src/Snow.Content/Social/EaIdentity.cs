using System.Net.Http.Headers;
using System.Text.Json;

namespace Snow.Content.Social;

public static class EaIdentity
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static readonly TimeSpan Remember = TimeSpan.FromDays(1);
    private static readonly TimeSpan Backoff = TimeSpan.FromMinutes(2);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ((string Pd, string DisplayName)? Found, DateTime At)> Known = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _limitedUntil;

    public static bool Limited => DateTime.UtcNow < _limitedUntil;

    public static async Task<(string Pd, string DisplayName)?> FindByEaIdAsync(string accessToken, string eaId, CancellationToken cancellationToken)
    {
        if (Known.TryGetValue(eaId, out var known) && DateTime.UtcNow - known.At < Remember) return known.Found;
        if (Limited) throw new HttpRequestException("EA is limiting player lookups right now; try again in a minute.", null, System.Net.HttpStatusCode.TooManyRequests);
        var (found, definite) = await LookUpAsync(accessToken, eaId, cancellationToken).ConfigureAwait(false);
        if (definite) Known[eaId] = (found, DateTime.UtcNow);
        return found;
    }

    private static async Task<((string Pd, string DisplayName)? Found, bool Definite)> LookUpAsync(string accessToken, string eaId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://gateway.ea.com/proxy/identity/personas?namespaceName=cem_ea_id&displayName={Uri.EscapeDataString(eaId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("X-Expand-Results", "true");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            _limitedUntil = DateTime.UtcNow + Backoff;
            throw new HttpRequestException("EA is limiting player lookups right now; try again in a minute.", null, response.StatusCode);
        }
        if (!response.IsSuccessStatusCode) return (null, false);
        return (Read(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)), true);
    }

    internal static (string Pd, string DisplayName)? Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("personas", out var personas) || !personas.TryGetProperty("persona", out var list) ||
                list.ValueKind != JsonValueKind.Array) return null;
            foreach (var p in list.EnumerateArray())
            {
                if (p.TryGetProperty("status", out var status) && status.GetString() is { } s && s != "ACTIVE") continue;
                var pd = p.TryGetProperty("pidId", out var id) ? id.ValueKind == JsonValueKind.Number ? id.GetRawText() : id.GetString() : null;
                var name = p.TryGetProperty("displayName", out var n) ? n.GetString() : null;
                if (pd is { Length: > 0 } && name is { Length: > 0 }) return (pd, name);
            }
            return null;
        }
        catch (JsonException) { return null; }
    }
}
