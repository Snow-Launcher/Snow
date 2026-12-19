using System.Text.Json.Nodes;
using Snow.App;
using Snow.Content.Servers;
using Xunit;

namespace Snow.Core.Tests;

public class SpartaGatewayTests
{
    private const string Server = """
        {
          "gameId": "11630729290914", "guid": "e180d642-f6b1-42fe-9a87-03c07d5bb82a",
          "name": "#03 [RUSH] | BATALHAO", "description": "BEM VINDO", "region": "SAm", "country": "BR", "ranked": false,
          "slots": { "Soldier": { "current": 64, "max": 64 }, "Spectator": { "current": 0, "max": 4 }, "Queue": { "current": 7, "max": 10 } },
          "mapName": "MP_Amiens", "mapNamePretty": "Amiens", "mapMode": "Conquest", "mapModePretty": "CONQUEST",
          "passwordProtected": false, "ip": "", "custom": false, "preset": "", "tickRate": 60, "serverType": "OFFICIAL"
        }
        """;

    [Fact]
    public void ReadServer_TakesSlotsMapAndMode()
    {
        var s = SpartaGateway.ReadServer(JsonNode.Parse(Server)!.AsObject())!;
        Assert.Equal(("11630729290914", "e180d642-f6b1-42fe-9a87-03c07d5bb82a"), (s.GameId, s.Guid));
        Assert.Equal((64, 64, 7, 10, 0, 4), (s.Players, s.MaxPlayers, s.Queue, s.QueueSlots, s.Spectators, s.SpectatorSlots));
        Assert.Equal(("MP_Amiens", "Amiens", "Conquest"), (s.Map, s.MapLabel, s.Mode));
        Assert.True(s.Official);
        Assert.Equal(60, s.TickRate);
        Assert.Null(s.Preset);
    }

    [Fact]
    public void ReadServer_SkipsEntriesWithoutAGameId_ServersWithoutAGuidAreKnownByGameId()
    {
        var official = SpartaGateway.ReadServer(JsonNode.Parse("""{"gameId":"123","name":"official"}""")!.AsObject())!;
        Assert.Null(official.Guid);
        var server = ServerBrowser.FromGateway("bfv", official);
        Assert.Equal(("123", ServerIdKind.GameId, (string?)null), (server.Id, server.IdKind, server.Guid));
        Assert.Null(SpartaGateway.ReadServer(JsonNode.Parse("""{"name":"x"}""")!.AsObject()));
    }

    [Fact]
    public void ReadDetails_ReadsRotationAndSettings()
    {
        var root = JsonNode.Parse(Server)!.AsObject();
        root["rotation"] = JsonNode.Parse("""[{"mapPrettyName":"Amiens","modePrettyName":"CONQUEST"},{"mapPrettyName":"Suez","modePrettyName":"WAR PIGEONS"}]""");
        root["settings"] = JsonNode.Parse("""{"Misc":{"KILL CAM":"on"},"Scales":{"TICKET COUNT":"1.0"}}""");
        root["fairfightEnabled"] = true;
        var d = SpartaGateway.ReadDetails(root)!;
        Assert.Equal([new SpartaRotationEntry("Amiens", "Conquest"), new SpartaRotationEntry("Suez", "War Pigeons")], d.Rotation);
        Assert.Contains(new SpartaSetting("Misc", "KILL CAM", "on"), d.Settings);
        Assert.Contains(new SpartaSetting("Scales", "TICKET COUNT", "1.0"), d.Settings);
        Assert.True(d.FairFight);
        Assert.False(d.PunkBuster);
    }

    [Fact]
    public void FromGateway_MakesAnUnpingableBf1Server()
    {
        var g = ServerBrowser.FromGateway("bf1", SpartaGateway.ReadServer(JsonNode.Parse(Server)!.AsObject())!);
        Assert.Equal(("bf1", "", 0), (g.Game, g.Ip, g.Port));
        Assert.Equal("11630729290914", g.GameId);
        Assert.Equal((4, 10), (g.SpectatorSlots, g.QueueSlots));
        Assert.Equal("Official", g.Preset);
        Assert.Equal(ServerSource.Gateway, g.Sources);
    }

    [Fact]
    public async Task List_SignsInOnce_AndSignsInAgainWhenTheSessionIsRefused()
    {
        var codes = 0;
        var refuseNext = false;
        var handler = new Gateway(method =>
        {
            if (method == "Authentication.getEnvIdViaAuthCode") return "{\"result\":{\"sessionId\":\"s" + codes + "\"}}";
            if (refuseNext) { refuseNext = false; return """{"error":{"code":-32501,"message":"Session expired"}}"""; }
            return "{\"result\":{\"gameservers\":[" + Server + "],\"hasMoreResults\":false}}";
        });
        using var http = new HttpClient(handler);
        var gateway = new SpartaGateway(SpartaGame.Bf1, _ => Task.FromResult<string?>($"code{++codes}"), http);

        Assert.Single(await gateway.ListPopulatedAsync());
        Assert.Single(await gateway.ListPopulatedAsync());
        Assert.Equal(1, codes);

        refuseNext = true;
        Assert.Single(await gateway.ListPopulatedAsync());
        Assert.Equal(2, codes);
        Assert.Equal("s2", handler.Sessions[^1]);
    }

    [Fact]
    public async Task List_AsksPerFreeSlotFilter_WhenOneRequestIsNotEnough()
    {
        var second = Server.Replace("e180d642", "aaaaaaaa", StringComparison.Ordinal).Replace("11630729290914", "1", StringComparison.Ordinal);
        var handler = new Gateway(method => method == "Authentication.getEnvIdViaAuthCode"
            ? """{"result":{"sessionId":"s"}}"""
            : "{\"result\":{\"gameservers\":[" + Server + "," + second + "],\"hasMoreResults\":true}}");
        using var http = new HttpClient(handler);
        var gateway = new SpartaGateway(SpartaGame.Bf1, _ => Task.FromResult<string?>("code"), http);

        var servers = await gateway.ListPopulatedAsync();

        Assert.Equal(2, servers.Count);
        Assert.Equal(1 + 1 + 4, handler.Methods.Count);
    }

    [Fact]
    public void GatewayDetails_KeepsPlayersWhenEaGivesNoDetails()
    {
        var server = ServerBrowser.FromGateway("bf1", SpartaGateway.ReadServer(JsonNode.Parse(Server)!.AsObject())!);
        var player = new ServerPlayer("a", 1, null, 0, 0, 0, 30, 95) { ClanTag = "MARO" };
        var d = ServerBrowser.GatewayDetails(server, null, [player]);
        Assert.Equal(player, Assert.Single(d.Players));
        Assert.Empty(d.Rotation);
    }

    private sealed class Gateway(Func<string, string> answer) : HttpMessageHandler
    {
        public List<string> Methods { get; } = [];
        public List<string?> Sessions { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var method = request.RequestUri!.Query.TrimStart('?');
            Methods.Add(method);
            Sessions.Add(request.Headers.TryGetValues("X-GatewaySession", out var v) ? v.Single() : null);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(answer(method)) });
        }
    }
}
