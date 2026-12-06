using Snow.Core.Game;

namespace Snow.Core.Tests;

public class GameStatusTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("StateChanged : State_Connecting State_ClaimReservation 783086198", GameStatus.Connecting)]
    [InlineData("StateChanged : State_GameLoading State_Game 783086198", GameStatus.GameLoading)]
    [InlineData("StateChanged : State_Game State_NA 783086198", GameStatus.Game)]
    public void States_come_out_by_name(string detail, string state)
    {
        var status = GameStatus.Parse(detail, At);

        Assert.Equal(state, status?.State);
        Assert.Null(status?.Error);
    }

    [Fact]
    public void A_join_error_carries_its_reason()
    {
        var status = GameStatus.Parse("Alert : ERR_DISCONNECT_GAME_WRONGPASSWORD 12 0 0", At);

        Assert.Equal("ERR_DISCONNECT_GAME_WRONGPASSWORD", status?.ErrorCode);
        Assert.Equal("Wrong server password.", status?.Error);
    }

    [Theory]
    [InlineData("Alert : 21 0 65535")]
    [InlineData("GameWaiting : 783086198")]
    [InlineData("StateChanged")]
    public void Other_messages_are_ignored(string detail) => Assert.Null(GameStatus.Parse(detail, At));

    [Fact]
    public void Unknown_codes_still_say_what_failed() =>
        Assert.Equal("The game couldn't join the server (ERR_SERVERCONNECT_SOMETHINGNEW).", GameStatus.Describe("ERR_SERVERCONNECT_SOMETHINGNEW"));
}
