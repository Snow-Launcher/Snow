using Snow.App;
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

    [Theory]
    [InlineData("ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER 0 23 -1 PunkBuster%20permanent%20ban%20issued%20for%20player%20%27Someone%27%20%20...%20GLOBAL",
        "PunkBuster kicked you from the server. Reason: PunkBuster permanent ban issued for player 'Someone' ... GLOBAL")]
    [InlineData("ERR_DISCONNECT_GAME_KICKEDBYADMIN 0 23 -1 50%25%20ping", "An admin kicked you from the server. Reason: 50% ping")]
    [InlineData("ERR_DISCONNECT_GAME_KICKEDBYADMIN 0 23 -1 3 strikes", "An admin kicked you from the server. Reason: 3 strikes")]
    [InlineData("ERR_DISCONNECT_GAME_KICKEDWITHBAN 0 23 -1", "You're banned from this server.")]
    [InlineData("ERR_DISCONNECT_GAME_KICKEDOUTDEMOOVER", "You were kicked from the server (ERR_DISCONNECT_GAME_KICKEDOUTDEMOOVER).")]
    public void A_kick_carries_the_servers_reason(string alert, string error)
    {
        var status = GameStatus.Parse("Alert : " + alert, At)!;

        Assert.True(status.IsRemoval);
        Assert.Equal(error, status.Error);
    }

    [Theory]
    [InlineData("ERR_DISCONNECT_GAME_GENERICERROR 0 6 -1 Service%20Communication%20Failure", "The connection to the server was lost. Reason: Service Communication Failure")]
    [InlineData("ERR_DISCONNECT_GAME_GENERICERROR 0 6 -1", "The connection to the server was lost.")]
    [InlineData("ERR_DISCONNECT_GAME_GENERICERROR 0 6 -1 0", "The connection to the server was lost.")]
    [InlineData("ERR_DISCONNECT_GAME_SERVERFULL Server full", "The server is full.")]
    public void A_lost_connection_carries_the_servers_reason_if_there_is_one(string alert, string error) =>
        Assert.Equal(error, GameStatus.Parse("Alert : " + alert, At)!.Error);

    [Fact]
    public void A_very_long_reason_is_cut()
    {
        var status = GameStatus.Parse("Alert : ERR_DISCONNECT_GAME_KICKEDBYADMIN 0 23 -1 " + new string('x', 900), At)!;

        Assert.EndsWith(new string('x', 300) + "…", status.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 301), status.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_kick_or_a_lost_connection_needs_a_notice_once_no_join_card_shows_it()
    {
        static GameStatus Seen(string detail) => GameStatus.Parse(detail, At)!;
        var connecting = Seen("StateChanged : State_Connecting State_Game 1");
        var playing = Seen("StateChanged : State_Game State_NA 1");
        var loading = Seen("StateChanged : State_GameLoading State_Game 1");
        var kick = Seen("Alert : ERR_DISCONNECT_GAME_KICKEDBYADMIN 0 23 -1 bye");
        var lost = Seen("Alert : ERR_DISCONNECT_GAME_GENERICERROR 0 6 -1");
        var left = Seen("Alert : ERR_DISCONNECT_GAME_DISCONNECTEDBYCLIENT 7 1 0");
        var watch = new RemovalWatch();

        bool[] Notices(bool joinCardShows, params GameStatus[] seen) => seen.Select(s => watch.NeedsNotice(s, joinCardShows)).ToArray();

        Assert.Equal([false, false, false], Notices(joinCardShows: true, connecting, loading, kick));
        Assert.Equal([false, false, true, false], Notices(joinCardShows: true, playing, loading, kick, kick));
        Assert.Equal([false, true, false], Notices(joinCardShows: true, playing, lost, lost));
        Assert.Equal([false, false, false], Notices(joinCardShows: true, connecting, loading, lost));
        Assert.Equal([false, false, true], Notices(joinCardShows: false, connecting, loading, lost));
        Assert.Equal([false, false], Notices(joinCardShows: false, playing, left));
        Assert.Equal([false, true], Notices(joinCardShows: false, connecting, left));
        Assert.Equal([false, false, false], Notices(joinCardShows: true, playing, connecting, kick));
        Assert.Equal([false, false, true, false], Notices(joinCardShows: false, connecting, loading, kick, kick));
        Assert.Equal([false, false, true], Notices(joinCardShows: false, connecting, playing, kick));
    }

    [Fact]
    public void Starting_the_game_again_counts_as_a_switch_but_finding_it_running_does_not()
    {
        var play = new PlayState();
        var game = new GameProfile("bf3", "Battlefield 3", "", "", "", "", "", "", "");
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        play.Start(game, foundRunning: true);
        Assert.False(play.StartedSince(game.Id, before));
        play.Start(game);
        Assert.True(play.StartedSince(game.Id, before));
        Assert.False(play.StartedSince(game.Id, DateTimeOffset.UtcNow.AddSeconds(1)));
    }

    [Fact]
    public void Unknown_codes_still_say_what_failed() =>
        Assert.Equal("The game couldn't join the server (ERR_SERVERCONNECT_SOMETHINGNEW).", GameStatus.Describe("ERR_SERVERCONNECT_SOMETHINGNEW"));
}
