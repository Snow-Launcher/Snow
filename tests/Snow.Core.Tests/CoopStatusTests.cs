using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class CoopStatusTests
{
    [Theory]
    [InlineData("StateChanged : State_MatchmakeCoOp", true)]
    [InlineData("StateChanged : State_Matchmaking", true)]
    [InlineData("StateChanged : State_GameLoading", false)]
    public void MatchmakingIsRecognised(string detail, bool matchmaking) =>
        Assert.Equal(matchmaking, GameStatus.Parse(detail, DateTimeOffset.UnixEpoch)!.IsMatchmaking);

    [Fact]
    public void AFailedMatchmakingSaysSoInsteadOfLeavingAServer()
    {
        var status = GameStatus.Parse("Alert : ERR_MATCHMAKE_FAILED", DateTimeOffset.UnixEpoch)!;
        Assert.StartsWith("No co-op match was found.", status.Error, StringComparison.Ordinal);
        Assert.Equal("Co-op matchmaking failed (ERR_MATCHMAKE_TIMEOUT).", GameStatus.Describe("ERR_MATCHMAKE_TIMEOUT"));
    }
}
