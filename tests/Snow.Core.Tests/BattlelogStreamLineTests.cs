using Snow.LocalServer.Battlelog;

namespace Snow.Core.Tests;

public sealed class BattlelogStreamLineTests
{
    [Theory]
    [InlineData("StateChanged : State_Game State_ClaimReservation 42", "StateChanged\tState_Game\tState_ClaimReservation\t42")]
    [InlineData("StateChanged : State_Init", "StateChanged\tState_Init")]
    [InlineData("StateChanged : State_Starting State_ClaimReservation 0", "StateChanged\tState_Starting\tState_ClaimReservation\t0")]
    [InlineData("GameLeaving : 1", "GameLeaving\t:\t1")]
    [InlineData("LevelLoaded : Levels/MP_Subway/MP_Subway ConquestSmall0", "LevelLoaded\t:\tLevels/MP_Subway/MP_Subway\tConquestSmall0")]
    [InlineData("Message with  two spaces", "Message\twith\t\ttwo\tspaces")]
    public void Game_states_become_tab_separated_stream_lines(string state, string expected) =>
        Assert.Equal(expected, BattlelogGameState.ToStreamLine(state));

    [Theory]
    [InlineData("Alert : ERR_DISCONNECT_GAME_SERVERFULL Server full", "Alert\t\tERR_DISCONNECT_GAME_SERVERFULL\tServer\tfull")]
    [InlineData("StateChanged : ERR_DISCONNECT", "StateChanged\t\tERR_DISCONNECT")]
    [InlineData("StateChanged: ERR_MATCHMAKE_FAILED", "StateChanged\tERR_MATCHMAKE_FAILED")]
    public void An_error_after_a_spaced_colon_keeps_an_empty_first_argument_so_battlelog_reads_the_code_second(string state, string expected) =>
        Assert.Equal(expected, BattlelogGameState.ToStreamLine(state));
}
