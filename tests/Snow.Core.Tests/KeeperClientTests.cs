using Snow.Content.Servers;

namespace Snow.Core.Tests;

public sealed class KeeperClientTests
{
    private const string Snapshot = """
        {"lastUpdated":1796563,"snapshot":{"status":"SUCCESS","gameId":18014398529844914,"gameMode":"AirSuperiority","mapVariant":0,
         "currentMap":"XP1/Levels/XP1_001/XP1_001","maxPlayers":10,"waitingPlayers":0,"roundTime":5942,"defaultRoundTimeMultiplier":0,
         "conquest":{"2":{"tickets":120,"ticketsMax":300},"1":{"tickets":200,"ticketsMax":300}},
         "teamInfo":{"0":{"faction":0,"players":{}},
                     "1":{"faction":0,"players":{"1006724332667":{"name":"Pilot","tag":"DF","rank":140,"score":5066,"kills":8,"deaths":2,"squad":1,"role":1}}},
                     "2":{"faction":1,"players":{"368782830":{"name":"Wingman","tag":"","rank":5,"score":2783,"kills":4,"deaths":7,"squad":0,"role":1}}}}}}
        """;

    [Fact]
    public void A_snapshot_feeds_the_server_page_like_the_bf3_query()
    {
        var snapshot = KeeperClient.ReadSnapshot(Snapshot)!;

        var (players, tickets, maxPlayers) = Snow.App.ServerBrowser.ReadLive(snapshot);

        Assert.Equal(10, maxPlayers);
        Assert.Equal([200, 120], tickets);
        var pilot = players.Single(p => p.Name == "Pilot");
        Assert.Equal((1, "Alpha", 5066, 8, 2, 140, "DF"), (pilot.Team, pilot.Squad, pilot.Score, pilot.Kills, pilot.Deaths, pilot.Rank, pilot.ClanTag));
        Assert.Null(players.Single(p => p.Name == "Wingman").ClanTag);
    }

    [Theory]
    [InlineData("No such game")]
    [InlineData("""{"snapshot":{"status":"ERROR"}}""")]
    [InlineData("""{"lastUpdated":1}""")]
    public void Anything_but_a_successful_snapshot_is_no_snapshot(string text) => Assert.Null(KeeperClient.ReadSnapshot(text));
}
