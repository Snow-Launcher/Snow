using System.Net;
using System.Text;
using Snow.Core.Auth;
using Snow.Core.Battlelog;
using Snow.LocalServer.Lsx;
using Xunit;

namespace Snow.Core.Tests;

public class ReviewFixTests
{
    private sealed class FixedResponse(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    private static TokenClient ClientAnswering(string json) => new(new HttpClient(new FixedResponse(json)), new OAuthOptions());

    [Fact]
    public async Task Refresh_without_a_new_refresh_token_keeps_the_old_one()
    {
        var tokens = await ClientAnswering("{\"access_token\":\"a\",\"expires_in\":3600}").RefreshAsync("old-refresh", CancellationToken.None);

        Assert.Equal("a", tokens.AccessToken);
        Assert.Equal("old-refresh", tokens.RefreshToken);
    }

    [Fact]
    public async Task Refresh_with_a_new_refresh_token_takes_it()
    {
        var tokens = await ClientAnswering("{\"access_token\":\"a\",\"refresh_token\":\"new-refresh\",\"expires_in\":3600}")
            .RefreshAsync("old-refresh", CancellationToken.None);

        Assert.Equal("new-refresh", tokens.RefreshToken);
    }

    [Fact]
    public async Task Code_exchange_without_a_refresh_token_has_none()
    {
        var tokens = await ClientAnswering("{\"access_token\":\"a\"}").ExchangeCodeAsync("code", "verifier", CancellationToken.None);

        Assert.Null(tokens.RefreshToken);
    }

    [Theory]
    [InlineData((ushort)0)]
    [InlineData((ushort)0x6162)]
    public void Lsx_frames_keep_non_ascii_text(ushort seed)
    {
        var key = LsxCipher.MakeKey(seed);
        const string presence = "<LSX><Request id=\"9\"><SetPresence RichPresence=\"Hauptmenü · Straße\" /></Request></LSX>";

        Assert.Equal(presence, LsxCipher.Decrypt(LsxCipher.Encrypt(presence, key), key));
    }

    [Fact]
    public async Task A_cancelled_ea_app_lookup_stays_a_cancellation()
    {
        using var ea = new EaLocalClient();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ea.GetInstalledBaseGameOfferAsync(1, new CancellationToken(true)));
    }

    [Theory]
    [InlineData("{\"statuslink\":\"http://127.0.0.1:3215/game/launch/status/1\"}", "http://127.0.0.1:3215/game/launch/status/1")]
    [InlineData("{}", null)]
    [InlineData("", null)]
    [InlineData("OK", null)]
    public void Ea_app_launch_answer_gives_its_status_link_if_any(string body, string? expected) =>
        Assert.Equal(expected, EaLocalClient.StatusLink(body));
}
