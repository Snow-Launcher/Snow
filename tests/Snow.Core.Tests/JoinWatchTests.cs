using Snow.Core.Game;

namespace Snow.Core.Tests;

public class JoinWatchTests
{
    private static JoinWatch Watch(params string[] details)
    {
        var watch = new JoinWatch();
        foreach (var detail in details)
            if (GameStatus.Parse(detail, DateTimeOffset.UnixEpoch) is { } status)
                watch.Saw(status);
        return watch;
    }

    [Fact]
    public void Reaching_the_game_counts_as_joined()
    {
        var watch = Watch("StateChanged : State_Connecting", "StateChanged : State_GameLoading", "StateChanged : State_Game");
        Assert.Equal(JoinResult.Joined, watch.Result);
        Assert.Equal("[SiC] S1: joined.", watch.Summary("[SiC] S1"));
    }

    [Fact]
    public void Closing_while_connecting_with_no_error_is_a_failure()
    {
        var watch = Watch("StateChanged : State_Connecting");
        Assert.Equal(JoinResult.FailedWhileConnecting, watch.Result);
        Assert.Equal("[SiC] S1: the game closed while connecting, with no reason given.", watch.Summary("[SiC] S1"));
    }

    [Fact]
    public void An_error_while_connecting_is_rejected_not_a_silent_failure()
    {
        var watch = Watch("StateChanged : State_Connecting", "Alert : ERR_SERVERCONNECT_SERVERFULL");
        Assert.Equal(JoinResult.Rejected, watch.Result);
        Assert.Null(watch.Summary("[SiC] S1"));
    }

    [Fact]
    public void A_launch_that_never_connects_has_no_summary()
    {
        var watch = Watch("StateChanged : State_Starting", "StateChanged : State_MatchmakeCoOp");
        Assert.Equal(JoinResult.NeverConnected, watch.Result);
        Assert.Null(watch.Summary("Battlefield 3"));
    }

    [Fact]
    public void Being_kicked_after_playing_still_counts_as_joined()
    {
        var watch = Watch("StateChanged : State_Connecting", "StateChanged : State_Game", "Alert : ERR_DISCONNECT_GAME_KICKEDBYADMIN");
        Assert.Equal(JoinResult.Joined, watch.Result);
    }

    [Fact]
    public void A_fresh_connect_after_playing_is_judged_on_its_own()
    {
        var watch = Watch("StateChanged : State_Connecting", "StateChanged : State_Game", "StateChanged : State_Connecting");
        Assert.Equal(JoinResult.FailedWhileConnecting, watch.Result);
    }
}
