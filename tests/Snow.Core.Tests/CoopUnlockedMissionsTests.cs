using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class CoopUnlockedMissionsTests
{
    [Fact]
    public void OnlyTheChosenDifficultyIsKeptPerMission() =>
        Assert.Equal("COOP_010:NORMAL;COOP_007:NORMAL",
            JoinService.UnlockedAt("COOP_010:HARD,EASY,NORMAL;COOP_006:EASY;COOP_007:NORMAL,EASY", "NORMAL"));

    [Fact]
    public void AllSixMissionsStayWellUnderTheLengthThatHangsTheGame() =>
        Assert.True(JoinService.UnlockedAt(
            "COOP_010:HARD,EASY,NORMAL;COOP_006:HARD,EASY,NORMAL;COOP_007:HARD,EASY,NORMAL;COOP_002:HARD,EASY,NORMAL;COOP_003:HARD,EASY,NORMAL;COOP_009:HARD,EASY,NORMAL",
            "NORMAL").Length < 100);

    [Fact]
    public void NothingUnlockedStaysEmpty() => Assert.Equal("", JoinService.UnlockedAt("", "EASY"));

    [Theory]
    [InlineData("\\\"")]
    [InlineData("&quot;")]
    [InlineData("\"")]
    public void BattlelogsOwnCoopCommandIsShortenedWhateverTheQuoting(string q)
    {
        var command = $"-webMode COOP -requestState State_MatchmakeCoOp -requestStateParams \"<data mission={q}COOP_007{q} difficulty={q}HARD{q} " +
                      $"unlockedmissions={q}COOP_010:HARD,EASY,NORMAL;COOP_006:EASY,NORMAL{q} personaref={q}1{q}></data>\"";
        Assert.Equal(command.Replace($"COOP_010:HARD,EASY,NORMAL;COOP_006:EASY,NORMAL{q}", $"COOP_010:HARD{q}"), JoinService.ShortenCoopCommand(command));
    }

    [Fact]
    public void OtherCommandsAreLeftAlone()
    {
        const string command = "-webMode MP -requestState State_ConnectToGameId -requestStateParams \"<data gameid=\\\"1\\\"></data>\"";
        Assert.Equal(command, JoinService.ShortenCoopCommand(command));
    }
}
