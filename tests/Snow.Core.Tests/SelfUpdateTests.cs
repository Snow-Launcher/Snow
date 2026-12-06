using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public class SelfUpdateTests
{
    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("0.2.0-beta.1", "0.2.0")]
    [InlineData("0.1.0+7d49c45", "0.1.0")]
    [InlineData("1.2", "1.2.0")]
    public void Versions(string text, string version) => Assert.Equal(Version.Parse(version), SelfUpdate.ParseVersion(text));

    [Theory]
    [InlineData("0.1.0-test2+7d49c45", "v0.1.0-test2")]
    [InlineData("0.2.0+7d49c45", "v0.2.0")]
    [InlineData("0.2.0", "v0.2.0")]
    public void TheReleaseTagOfABuild(string informationalVersion, string tag) => Assert.Equal(tag, SelfUpdate.TagFor(informationalVersion));

    [Theory]
    [InlineData("v0.2.0", "0.1.0+abc", true)]
    [InlineData("v0.2.0", "0.2.0+abc", false)]
    [InlineData("v0.2.0", "0.2.0-test2+abc", true)]
    [InlineData("v0.2.0-test3", "0.2.0-test2+abc", false)]
    [InlineData("v0.1.0", "0.2.0-test2+abc", false)]
    public void NewerRelease(string tag, string current, bool newer) =>
        Assert.Equal(newer, SelfUpdate.IsNewer(new SnowRelease(SelfUpdate.ParseVersion(tag)!, tag, "u", "snow-linux-x64", null, null), current));

    [Fact]
    public void NotAVersion() => Assert.Null(SelfUpdate.ParseVersion("latest"));

    private const string Release = """
        {"tag_name":"v0.2.0","html_url":"https://github.com/FlashHit/Snow/releases/tag/v0.2.0","draft":false,
         "assets":[{"name":"snow-linux-x64","browser_download_url":"https://example/snow-linux-x64"},
                   {"name":"snow-win-x64.exe","browser_download_url":"https://example/snow-win-x64.exe"},
                   {"name":"snow-app-linux-x64","browser_download_url":"https://example/snow-app-linux-x64"},
                   {"name":"SHA256SUMS","browser_download_url":"https://example/SHA256SUMS"}]}
        """;

    [Fact]
    public void TheFileForThisSystem()
    {
        var r = SelfUpdate.ParseRelease(Release, "snow-linux-x64");
        Assert.NotNull(r);
        Assert.Equal(new Version(0, 2, 0), r!.Version);
        Assert.Equal("https://example/snow-linux-x64", r.AssetUrl);
        Assert.Equal("https://example/SHA256SUMS", r.ChecksumsUrl);
        Assert.Null(SelfUpdate.ParseRelease(Release, "snow-osx-arm64"));
        Assert.Null(SelfUpdate.ParseRelease(Release.Replace("\"draft\":false", "\"draft\":true"), "snow-linux-x64"));
    }

    [Fact]
    public void TheAppComesWithTheRelease()
    {
        var r = SelfUpdate.ParseRelease(Release, "snow-linux-x64", "snow-app-linux-x64");
        Assert.Equal("https://example/snow-app-linux-x64", r!.AppAssetUrl);
        Assert.Equal("snow-app-linux-x64", r.AppAssetName);

        var older = SelfUpdate.ParseRelease(Release, "snow-win-x64.exe", "snow-app-win-x64.exe");
        Assert.Null(older!.AppAssetUrl);
    }

    [Fact]
    public void ChecksumsBySha256sumsLine()
    {
        var sums = $"{new string('a', 64)}  snow-linux-x64\n{new string('B', 64)} *snow-win-x64.exe\n";
        Assert.Equal(new string('a', 64), SelfUpdate.ChecksumFor(sums, "snow-linux-x64"));
        Assert.Equal(new string('b', 64), SelfUpdate.ChecksumFor(sums, "snow-win-x64.exe"));
        Assert.Null(SelfUpdate.ChecksumFor(sums, "snow-osx-x64"));
    }
}
