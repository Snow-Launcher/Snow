using System.Net.Http.Headers;
using System.Text.Json;

namespace Snow.Core.Auth;

public sealed class TokenClient
{
    private readonly HttpClient _http;
    private readonly OAuthOptions _options;

    public TokenClient(HttpClient http, OAuthOptions options)
    {
        _http = http;
        _options = options;
    }

    public Task<TokenSet> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken)
    {
        var form = BaseForm("authorization_code");
        form["code"] = code;
        form["code_verifier"] = codeVerifier;
        form["redirect_uri"] = _options.RedirectUri.ToString();
        return SendAsync(form, null, cancellationToken);
    }

    public Task<TokenSet> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var form = BaseForm("refresh_token");
        form["refresh_token"] = refreshToken;
        return SendAsync(form, refreshToken, cancellationToken);
    }

    private Dictionary<string, string> BaseForm(string grantType)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = grantType,
            ["client_id"] = _options.ClientId,
            ["token_format"] = "JWS",
        };

        if (!string.IsNullOrEmpty(_options.ClientSecret))
        {
            form["client_secret"] = _options.ClientSecret;
        }

        return form;
    }

    private async Task<TokenSet> SendAsync(Dictionary<string, string> form, string? currentRefreshToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _options.TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Token request failed with HTTP {(int)response.StatusCode}: {body}");
        }

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var accessToken = root.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Token response had no access_token.");
        var refreshToken = root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } issued ? issued : currentRefreshToken;
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 3600;

        return new TokenSet(accessToken, refreshToken, DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }
}
