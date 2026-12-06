using System.Net;
using System.Text.RegularExpressions;

namespace Snow.Core.Auth;

public static class OoaLaunchToken
{
    private const string AuthorizeEndpoint = "https://accounts.ea.com/connect/auth";

    private static readonly string[] Scopes =
    {
        "basic.commerce.cartv2", "service.atom", "dp.client.default", "signin", "social_recommendation_user",
        "basic.optin.write", "basic.commerce.cartv2.write", "basic.billing", "external.social_information_ups_admin",
    };

    public static async Task<string> RequestAsync(string accessToken, CancellationToken cancellationToken)
    {
        var query = new List<KeyValuePair<string, string>>
        {
            new("client_id", "JUNO_PC_CLIENT"),
            new("sbiod_enabled", "false"),
            new("response_type", "token"),
            new("locale", "en_US"),
            new("pc_sign", PcSignProvider.Create()),
            new("nonce", Random.Shared.Next().ToString(CultureInfo.InvariantCulture)),
            new("scope", string.Join(' ', Scopes)),
            new("code_challenge_method", "S256"),
            new("code_challenge", Pkce.Create().Challenge),
            new("access_token", accessToken),
            new("token_format", "OPAQUE"),
            new("expires_in", "550"),
        };
        var url = AuthorizeEndpoint + "?" + string.Join("&", query.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);

        var location = response.Headers.Location?.OriginalString;
        if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.Redirect) || location is null)
            throw new InvalidOperationException($"EA did not issue a launch token (HTTP {(int)response.StatusCode}).");
        if (location.StartsWith("https://signin.ea.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("EA wants an interactive sign-in for the launch token; run: snow login");

        var match = Regex.Match(location, "[#?&]access_token=([^&]+)");
        if (!match.Success) throw new InvalidOperationException("EA's redirect carried no launch token.");
        return Uri.UnescapeDataString(match.Groups[1].Value);
    }
}
