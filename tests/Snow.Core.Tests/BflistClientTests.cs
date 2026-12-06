using Snow.Content.Servers;
using Xunit;

namespace Snow.Core.Tests;

public class BflistClientTests
{
    private const string Bf3Server = """
        {
          "guid": "d51411f6-4ef8-454d-8b72-a4f80df906ad", "ip": "94.250.194.4", "port": 25200,
          "name": "Cloverfield :: TOTAL WAR", "numPlayers": 36, "maxPlayers": 64,
          "map": "MP_013", "mapLabel": "Damavand Peak", "gameType": "ConquestLarge",
          "password": false, "ranked": true, "punkbuster": true, "region": "EU", "country": "DE",
          "teams": [ { "tickets": 998.397 } ],
          "players": [ { "name": "McWhooopper", "team": 1, "squad": 2, "squadLabel": "Bravo",
                         "kills": 7, "deaths": 10, "score": 2916, "rank": 6, "ping": 31 } ]
        }
        """;

    private const string VuServer = """
        { "guid": "5ad59206985c4101a403c017c93f8196", "ip": "213.190.31.94", "port": 25215,
          "name": "VU BFLAG (EU)", "numPlayers": 0, "maxPlayers": 10, "map": "MP_001", "password": true }
        """;

    [Fact]
    public void Parse_ReadsServerAndPlayers()
    {
        var s = BflistClient.Parse(Bf3Server)!;
        Assert.Equal("d51411f6-4ef8-454d-8b72-a4f80df906ad", s.Guid);
        Assert.Equal(36, s.NumPlayers);
        Assert.Equal("Damavand Peak", s.MapLabel);
        Assert.True(s.PunkBuster);
        var p = Assert.Single(s.Players);
        Assert.Equal(("McWhooopper", 1, 2, "Bravo"), (p.Name, p.Team, p.Squad, p.SquadLabel));
        Assert.Equal(998.397, Assert.Single(s.Teams!).Tickets);
    }

    [Fact]
    public void Tickets_AreWholeTickets_RoundedDown()
    {
        var teams = new[] { new BflistTeam(998.397), new BflistTeam(0.9), new BflistTeam(null) };
        Assert.Equal(new int?[] { 998, 0, null }, Snow.App.ServerBrowser.WholeTickets(teams));
    }

    [Fact]
    public void Parse_FillsWhatVuLeavesOut()
    {
        var s = BflistClient.Parse(VuServer)!;
        Assert.True(s.Password);
        Assert.Null(s.Ranked);
        Assert.Empty(s.Players);
    }

    private sealed class Pages(Func<Uri, string> answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(answer(request.RequestUri!)) });
        }
    }

    private static string Server(string ip, int port) => $$"""{"guid":"g-{{ip}}-{{port}}","ip":"{{ip}}","port":{{port}},"name":"s"}""";

    [Fact]
    public async Task ListServers_DropsServersRepeatedAcrossPages()
    {
        var handler = new Pages(uri => uri.Query.Contains("cursor=c1", StringComparison.Ordinal)
            ? $$"""{"servers":[{{Server("1.1.1.2", 25200)}},{{Server("1.1.1.3", 25200)}}],"hasMore":false}"""
            : $$"""{"servers":[{{Server("1.1.1.1", 25200)}},{{Server("1.1.1.2", 25200)}}],"cursor":"c1","hasMore":true}""");
        using var http = new HttpClient(handler);
        var client = new BflistClient(http);
        var servers = await client.ListServersAsync(BfGame.Bf4);
        Assert.Equal(["1.1.1.1", "1.1.1.2", "1.1.1.3"], servers.Select(s => s.Ip));
    }

    [Fact]
    public async Task ListServers_StopsWhenTheCursorRepeats()
    {
        var handler = new Pages(_ => $$"""{"servers":[{{Server("1.1.1.1", 25200)}}],"cursor":"same","hasMore":true}""");
        using var http = new HttpClient(handler);
        var client = new BflistClient(http);
        Assert.Single(await client.ListServersAsync(BfGame.Bf4));
        Assert.Equal(2, handler.Asked.Count);
    }

    [Fact]
    public async Task GetServer_EscapesTheAddress()
    {
        var handler = new Pages(_ => Server("1.1.1.1", 25200));
        using var http = new HttpClient(handler);
        var client = new BflistClient(http);
        await client.GetServerAsync(BfGame.Bf4, "1.1.1.1/../x", 25200);
        Assert.EndsWith("/bf4/servers/1.1.1.1%2F..%2Fx:25200", handler.Asked[0].AbsoluteUri, StringComparison.Ordinal);
    }
}
