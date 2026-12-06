using Snow.Core.Auth;
using Xunit;

namespace Snow.Core.Tests;

public class PkceTests
{
    [Fact]
    public void Challenge_matches_rfc7636_example()
    {
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        const string expected = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

        Assert.Equal(expected, Pkce.Challenge(verifier));
    }

    [Fact]
    public void Create_produces_valid_verifier_length_and_charset()
    {
        var pair = Pkce.Create();

        Assert.True(pair.Verifier.Length is >= 43 and <= 128);
        Assert.Matches("^[A-Za-z0-9\\-._~]+$", pair.Verifier);
        Assert.Equal(Pkce.Challenge(pair.Verifier), pair.Challenge);
    }
}

public class AuthorizationRequestTests
{
    private sealed class FixedPcSign(string value) : IPcSignProvider
    {
        public Task<string> CreateAsync(CancellationToken cancellationToken) => Task.FromResult(value);
    }

    [Fact]
    public async Task Build_includes_pkce_state_and_pc_sign()
    {
        var options = new OAuthOptions();

        var request = await AuthorizationRequestBuilder.BuildAsync(
            options, new FixedPcSign("test-sign"), CancellationToken.None);

        var query = request.Url.Query;
        Assert.StartsWith("https://accounts.ea.com/connect/auth?", request.Url.ToString());
        Assert.Contains("code_challenge_method=S256", query);
        Assert.Contains("response_type=code", query);
        Assert.Contains($"state={request.State}", query);
        Assert.Contains("pc_sign=test-sign", query);
        Assert.NotEmpty(request.CodeVerifier);
    }

    [Fact]
    public async Task Build_without_pc_sign_provider_fails_explicitly()
    {
        var options = new OAuthOptions();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AuthorizationRequestBuilder.BuildAsync(options, new NotConfiguredPcSignProvider(), CancellationToken.None));
    }
}

public class AuthCallbackParserTests
{
    private const string Path = "/auth";

    [Fact]
    public void Parses_code_and_state()
    {
        var callback = AuthCallbackParser.Parse("GET /auth?code=abc123&state=xyz HTTP/1.1", Path);

        Assert.NotNull(callback);
        Assert.Equal("abc123", callback!.Code);
        Assert.Equal("xyz", callback.State);
    }

    [Fact]
    public void Ignores_other_paths()
    {
        Assert.Null(AuthCallbackParser.Parse("GET /favicon.ico HTTP/1.1", Path));
    }

    [Fact]
    public void Throws_on_provider_error()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AuthCallbackParser.Parse("GET /auth?error=access_denied&state=xyz HTTP/1.1", Path));
    }

    [Fact]
    public void Throws_when_code_missing()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AuthCallbackParser.Parse("GET /auth?state=xyz HTTP/1.1", Path));
    }
}

