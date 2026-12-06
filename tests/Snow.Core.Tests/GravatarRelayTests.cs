using System.Text;
using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class GravatarRelayTests
{
    [Theory]
    [InlineData("/avatar/7823b91e09ace4dc39310bcaa02a47c4", true)]
    [InlineData("/avatar/7823b91e09ace4dc39310bcaa02a47c4?s=50&d=mm", true)]
    [InlineData("/avatar/7823b91e09ace4dc39310bcaa02a47c4.png?s=50", true)]
    [InlineData("/avatar/../../etc/passwd", false)]
    [InlineData("/avatar/xyz", false)]
    [InlineData("/", false)]
    [InlineData("/profile/abc", false)]
    public void OnlyAvatarsAreRelayed(string target, bool relayed) => Assert.Equal(relayed, GravatarRelay.IsAvatarPath(target));

    [Theory]
    [InlineData("GET /avatar/abc?s=1 HTTP/1.1\r\nHost: www.gravatar.com\r\n\r\n", "/avatar/abc?s=1")]
    [InlineData("HEAD /x HTTP/1.0\r\n\r\n", "/x")]
    [InlineData("POST /avatar/abc HTTP/1.1\r\n\r\n", null)]
    [InlineData("garbage", null)]
    public async Task ReadsTheRequestTarget(string request, string? target)
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(request));
        Assert.Equal(target, await GravatarRelay.ReadRequestTargetAsync(stream, CancellationToken.None));
    }
}

public class GravatarRedirectTests
{
    [Theory]
    [InlineData("http://i1.wp.com/eaassets-a.akamaihd.net/x.png", "https://i1.wp.com/eaassets-a.akamaihd.net/x.png")]
    [InlineData("https://secure.gravatar.com/avatar/a", "https://secure.gravatar.com/avatar/a")]
    [InlineData("/avatar/b?s=1", "https://secure.gravatar.com/avatar/b?s=1")]
    public void RedirectsAreUpgradedToHttps(string location, string expected) =>
        Assert.Equal(expected, GravatarRelay.UpgradedRedirect(new Uri(location, UriKind.RelativeOrAbsolute))!.ToString());

    [Fact]
    public void OtherSchemesAreNotFollowed() => Assert.Null(GravatarRelay.UpgradedRedirect(new Uri("file:///etc/passwd")));
}
