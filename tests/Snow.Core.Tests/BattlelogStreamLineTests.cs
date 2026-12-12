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
    [InlineData("Alert : ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER 0 23 -1 PunkBuster%20permanent%20ban",
        "Alert\tERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER\t0\t23\t-1\tPunkBuster%20permanent%20ban")]
    [InlineData("StateChanged : ERR_DISCONNECT", "StateChanged\tERR_DISCONNECT")]
    [InlineData("StateChanged: ERR_MATCHMAKE_FAILED", "StateChanged\tERR_MATCHMAKE_FAILED")]
    public void An_errors_name_comes_first_so_battlelog_reads_its_source_and_reason_after_it(string state, string expected) =>
        Assert.Equal(expected, BattlelogGameState.ToStreamLine(state));

    [Fact]
    public void An_error_reaches_battlelog_even_when_the_game_closes_right_after_it()
    {
        var game = new BattlelogGameState();
        var kicked = new DateTime(2026, 12, 12, 4, 0, 0, DateTimeKind.Utc);
        const string error = "-GAME\tAlert\tERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER\t0\t23\t-1\tbanned";

        game.Receive("StateChanged : State_GameLoading State_Game 42", kicked.AddSeconds(-9));
        Assert.Equal((200, "-GAME\tStateChanged\tState_GameLoading\tState_Game\t42"), game.Build(alive: true, kicked.AddSeconds(-8)));

        game.Receive("Alert : ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER 0 23 -1 banned", kicked);
        game.Receive("StateChanged : State_GameLeaving State_NA 42", kicked);

        Assert.Equal((200, error), game.Build(alive: true, kicked.AddSeconds(1)));
        Assert.Equal((200, error), game.Build(alive: false, kicked.AddSeconds(4)));
        Assert.Equal((200, "-GAME\tStateChanged\tGAMEISGONE"), game.Build(alive: false, kicked.AddSeconds(6)));
    }

    [Fact]
    public void An_error_waits_for_a_background_tab_but_not_forever()
    {
        var kicked = new DateTime(2026, 12, 12, 4, 0, 0, DateTimeKind.Utc);
        (int, string) Asked(double seconds)
        {
            var game = new BattlelogGameState();
            game.Build(alive: true, kicked.AddMinutes(-20));
            game.Receive("Alert : ERR_DISCONNECT_GAME_KICKEDBYADMIN 0 22 -1 bye", kicked);
            return game.Build(alive: false, kicked.AddSeconds(seconds));
        }

        Assert.Equal((200, "-GAME\tAlert\tERR_DISCONNECT_GAME_KICKEDBYADMIN\t0\t22\t-1\tbye"), Asked(62));
        Assert.Equal((200, "-GAME\tStateChanged\tGAMEISGONE"), Asked(121));
    }
}
