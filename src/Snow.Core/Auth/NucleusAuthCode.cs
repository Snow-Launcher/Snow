namespace Snow.Core.Auth;

public static class NucleusAuthCode
{
    public static async Task<string?> ExchangeAsync(
        Uri authorizeEndpoint, string clientId, string accessToken, string pcSign, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(accessToken)) return null;

        var query = new List<KeyValuePair<string, string>>
        {
            new("client_id", clientId),
            new("sbiod_enabled", "false"),
            new("response_type", "code"),
            new("locale", "en_US"),
            new("pc_sign", pcSign),
            new("nonce", Random.Shared.Next().ToString(CultureInfo.InvariantCulture)),
            new("access_token", accessToken),
        };
        var qs = string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        var url = new UriBuilder(authorizeEndpoint) { Query = qs }.Uri;

        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler);
        using var resp = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);

        var location = resp.Headers.Location?.ToString();
        if (string.IsNullOrEmpty(location)) return null;
        if (location.StartsWith("https://signin.ea.com", StringComparison.OrdinalIgnoreCase)) return null;

        return ExtractParam(location, "code");
    }

    private static string? ExtractParam(string location, string name)
    {
        var hash = location.IndexOf('#');
        var q = location.IndexOf('?');
        var part = hash >= 0 ? location[(hash + 1)..] : (q >= 0 ? location[(q + 1)..] : null);
        if (part is null) return null;
        foreach (var pair in part.Split('&'))
        {
            var eq = pair.IndexOf('=');
            if (eq > 0 && pair[..eq].Equals(name, StringComparison.Ordinal))
                return Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }
}
