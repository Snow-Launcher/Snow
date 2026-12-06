using Snow.Core.Platform;

namespace Snow.Core.Tests;

public sealed class WineVersionTests
{
    [Theory]
    [InlineData("wine-11.0", "11.0")]
    [InlineData("wine-9.0 (Ubuntu 9.0~repack-4build3)", "9.0")]
    [InlineData("wine-12.0-rc1 (Staging)", "12.0")]
    [InlineData("wine-10.20", "10.20")]
    [InlineData("not wine", null)]
    public void The_version_is_read_from_wine_s_answer(string output, string? expected) =>
        Assert.Equal(expected, WineVersion.Parse(output)?.ToString());

    [Fact]
    public void Only_a_wine_older_than_the_tested_one_gets_a_note()
    {
        Assert.Contains("older than 11.0", WineVersion.OlderNote(new Version(9, 0)));
        Assert.Null(WineVersion.OlderNote(new Version(11, 0)));
        Assert.Null(WineVersion.OlderNote(new Version(12, 0)));
        Assert.Null(WineVersion.OlderNote(null));
    }
}
