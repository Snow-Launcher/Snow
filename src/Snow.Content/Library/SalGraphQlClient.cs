using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Snow.Content.Library;

public sealed class SalGraphQlClient : IDisposable
{
    private const string Endpoint = "https://service-aggregation-layer.juno.ea.com/graphql";

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _accessToken;

    public SalGraphQlClient(string accessToken, HttpClient? http = null)
    {
        _accessToken = accessToken ?? throw new ArgumentNullException(nameof(accessToken));
        _http = http ?? new HttpClient();
        _ownsHttp = http is null;
    }

    public async Task<JsonElement> QueryAsync(
        string operationName, string query, object variables, CancellationToken cancellationToken)
    {
        var hash = Sha256Hex(query);
        var variablesJson = JsonSerializer.Serialize(variables);
        var extensionsJson =
            $"{{\"persistedQuery\":{{\"version\":1,\"sha256Hash\":\"{hash}\"}}}}";

        var getUrl = $"{Endpoint}?operationName={Uri.EscapeDataString(operationName)}" +
                     $"&variables={Uri.EscapeDataString(variablesJson)}" +
                     $"&extensions={Uri.EscapeDataString(extensionsJson)}";
        var (ok, data, _, _) = await SendAsync(HttpMethod.Get, getUrl, null, operationName, cancellationToken)
            .ConfigureAwait(false);
        if (ok) return data;

        var body = JsonSerializer.Serialize(new
        {
            operationName,
            variables,
            query,
            extensions = new { persistedQuery = new { version = 1, sha256Hash = hash } },
        });
        var (ok2, data2, _, detail2) =
            await SendAsync(HttpMethod.Post, Endpoint, body, operationName, cancellationToken).ConfigureAwait(false);
        if (ok2) return data2;
        throw new SalGraphQlException($"SAL {operationName} failed: {detail2}");
    }

    public async Task<JsonElement> RawQueryAsync(string query, object? variables, CancellationToken cancellationToken)
    {
        var body = variables is not null
            ? JsonSerializer.Serialize(new { query, variables })
            : JsonSerializer.Serialize(new { query });
        var (ok, data, _, detail) = await SendAsync(HttpMethod.Post, Endpoint, body, "raw", cancellationToken).ConfigureAwait(false);
        if (ok) return data;
        throw new SalGraphQlException($"SAL query failed: {detail}");
    }

    private async Task<(bool Ok, JsonElement Data, bool Miss, string Detail)> SendAsync(
        HttpMethod method, string url, string? body, string operationName, CancellationToken cancellationToken)
    {
        if (EaBlock.Until is { } blockedUntil) throw new SalGraphQlException($"SAL {operationName} skipped: {EaBlock.Message(blockedUntil)}");
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Headers.TryAddWithoutValidation("x-client-id", "EAX-JUNO-CLIENT");
        request.Headers.TryAddWithoutValidation("User-Agent", "EAApp/PC/13.463.0.5976");
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (System.Text.Json.JsonException)
        {
            if (IsBlockPage(json))
            {
                EaBlock.Mark();
                throw new SalGraphQlException($"SAL {operationName} failed: HTTP {(int)response.StatusCode}: {EaBlock.Message(EaBlock.Until ?? DateTime.UtcNow)}");
            }
            return (false, default, false, $"HTTP {(int)response.StatusCode}: {NotJson(json)}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            {
                var codes = errors.EnumerateArray()
                    .Select(e => e.TryGetProperty("message", out var m) ? m.GetString() : null)
                    .Where(m => !string.IsNullOrEmpty(m))
                    .ToList();
                var joined = string.Join("; ", codes);
                var miss = joined.Contains("PersistedQueryNotFound", StringComparison.OrdinalIgnoreCase);
                if (Environment.GetEnvironmentVariable("SNOW_SAL_DEBUG") == "1")
                {
                    return (false, default, miss, $"HTTP {(int)response.StatusCode} [{method}]: {Truncate(json, 1500)}");
                }
                return (false, default, miss, $"HTTP {(int)response.StatusCode}: {joined}");
            }

            if (!response.IsSuccessStatusCode)
            {
                return (false, default, false, $"HTTP {(int)response.StatusCode}: {Truncate(json, 300)}");
            }

            var data = root.TryGetProperty("data", out var d) ? d.Clone() : default;
            return (true, data, false, "");
        }
    }

    private static string Sha256Hex(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static bool IsBlockPage(string body) => body.Contains("Access Denied", StringComparison.OrdinalIgnoreCase);

    private static string NotJson(string body) =>
        body.TrimStart().StartsWith('<') ? "EA answered with a web page instead of data" : Truncate(body, 300);

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}

public sealed class SalGraphQlException(string message) : Exception(message);
