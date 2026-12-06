using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class SiteApiTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8765", true)]
    [InlineData("http://localhost:3000", true)]
    [InlineData("https://snow-launcher.github.io", true)]
    [InlineData("https://snow-launcher.github.io/", true)]
    [InlineData("https://battlelog.battlefield.com", true)]
    [InlineData("https://battlelog.battlefield.com.evil.example", false)]
    [InlineData("http://battlelog.battlefield.com", false)]
    [InlineData("https://other.github.io", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("https://127.0.0.1.evil.example", false)]
    [InlineData("null", false)]
    [InlineData("", false)]
    public void Only_the_website_battlelog_and_local_pages(string origin, bool allowed) => Assert.Equal(allowed, SiteApi.IsAllowedOrigin(origin, siteOrigin: null));
}
