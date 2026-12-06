using Snow.Content.Social;
using Xunit;

namespace Snow.Core.Tests;

public class FriendsServiceTests
{
    [Theory]
    [InlineData("wastaLORD", "wastaLORD", "1", "wastaLORD")]
    [InlineData("2fd87feaabc1b559", "SORROWFUL_LAWY", "1000501532052", "SORROWFUL_LAWY")]
    [InlineData("", "", "2424541042", "(unnamed player 2424541042)")]
    [InlineData(null, null, "7", "(unnamed player 7)")]
    [InlineData("Battlefield_Fan1", "x", "1", "Battlefield_Fan1")]
    public void BestName_SkipsPlaceholders(string? displayName, string? nickname, string pd, string expected) =>
        Assert.Equal(expected, FriendsService.BestName(displayName, nickname, pd));
}
