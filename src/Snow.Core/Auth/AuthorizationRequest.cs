using System.Security.Cryptography;

namespace Snow.Core.Auth;

public sealed record AuthorizationRequest(Uri Url, string State, string CodeVerifier);

public static class AuthorizationRequestBuilder
{
    public static async Task<AuthorizationRequest> BuildAsync(
        OAuthOptions options, IPcSignProvider pcSign, CancellationToken cancellationToken)
    {
        var pkce = Pkce.Create();
        var state = Pkce.Base64Url(RandomNumberGenerator.GetBytes(16));
        var pcSignValue = await pcSign.CreateAsync(cancellationToken).ConfigureAwait(false);

        var query = new List<KeyValuePair<string, string>>
        {
            new("client_id", options.ClientId),
            new("response_type", "code"),
            new("locale", "en_US"),
            new("code_challenge", pkce.Challenge),
            new("code_challenge_method", "S256"),
            new("state", state),
            new("pc_sign", pcSignValue),
            new("prompt", "login"),
        };

        var queryString = string.Join("&", query.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

        var url = new UriBuilder(options.AuthorizeEndpoint) { Query = queryString }.Uri;
        return new AuthorizationRequest(url, state, pkce.Verifier);
    }
}
