using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class WineGameSetupTests
{
    private static readonly WineConfig General = new()
    {
        Runner = WineRunner.Wine, Prefix = "/games/ea",
        Games = new()
        {
            ["bf2042"] = new WineGameOverride(Runner: WineRunner.Umu, Prefix: "/games/umu"),
            ["bf4"] = new WineGameOverride(Wine: "/opt/wine-staging/bin/wine"),
            ["bfh"] = new WineGameOverride(Runner: WineRunner.Umu),
        },
    };

    [Fact]
    public void AGameWithoutItsOwnUsesTheGeneral() => Assert.Same(General, General.ForGame("bf3"));

    [LinuxOnlyFact]
    public void OnlyWhatsSetDiffers()
    {
        var bf2042 = General.ForGame("bf2042");
        Assert.Equal(WineRunner.Umu, bf2042.Runner);
        Assert.Equal("/games/umu", bf2042.Prefix);
        var bf4 = General.ForGame("bf4");
        Assert.Equal(WineRunner.Wine, bf4.Runner);
        Assert.Equal("/games/ea", bf4.Prefix);
        Assert.Equal("/opt/wine-staging/bin/wine", bf4.Wine);
    }

    [Fact]
    public void AnotherRunnerWithoutAPrefixGetsThatRunnersOwn()
    {
        var bfh = General.ForGame("bfh");
        Assert.Equal(WineRunner.Umu, bfh.Runner);
        Assert.NotEqual("/games/ea", bfh.Prefix);
    }

    [LinuxOnlyFact]
    public void TheScopeAppliesInsideAndRestoresAfter()
    {
        using (Wine.Use(General.ForGame("bf2042"))) Assert.Equal("/games/umu", Wine.Prefix);
        Assert.NotEqual("/games/umu", Wine.Prefix);
    }
}

public class DownloadLimitTests
{
    [Theory]
    [InlineData("5M", 5L << 20)]
    [InlineData("5MB", 5L << 20)]
    [InlineData("2.5m", (long)(2.5 * (1 << 20)))]
    [InlineData("500K", 500L << 10)]
    [InlineData("500kb/s", 500L << 10)]
    [InlineData("1G", 1L << 30)]
    [InlineData("8", 8L << 20)]
    [InlineData("off", 0L)]
    [InlineData("0", 0L)]
    public void Parses(string text, long bytes) => Assert.Equal(bytes, Snow.Content.Download.DownloadLimit.Parse(text));

    [Fact]
    public void RejectsNonsense() => Assert.Null(Snow.Content.Download.DownloadLimit.Parse("fast"));

    [Fact]
    public void WhilePlayingFallsBackToTheGeneralCap()
    {
        var s = new Snow.App.SnowSettings { DownloadLimit = 10, DownloadLimitPlaying = 0 };
        Assert.Equal(10, s.DownloadLimitFor(playing: true));
        Assert.Equal(3, (s with { DownloadLimitPlaying = 3 }).DownloadLimitFor(playing: true));
        Assert.Equal(10, (s with { DownloadLimitPlaying = 3 }).DownloadLimitFor(playing: false));
    }
}
