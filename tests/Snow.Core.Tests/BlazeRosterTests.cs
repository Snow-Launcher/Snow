using System.Text;
using Snow.App;
using Snow.Content.Servers;
using Snow.Core.Auth;

namespace Snow.Core.Tests;

public class BlazeRosterTests
{
    [Fact]
    public void Heat2_ReadsWhatTheWriterWrote()
    {
        var bytes = new Heat2Writer().String("AUTH", "code").EmptyBlob("EXTB").Int("EXTI", 0).Int("BIG", 11631329420977).Int("NEG", -5).IntList("GIDL", 7, 300).ToArray();
        var fields = Heat2Reader.Read(bytes);
        Assert.Equal("code", fields["AUTH"]);
        Assert.Empty((byte[])fields["EXTB"]!);
        Assert.Equal((0L, 11631329420977L, -5L), ((long)fields["EXTI"]!, (long)fields["BIG"]!, (long)fields["NEG"]!));
        Assert.Equal(new object?[] { 7L, 300L }, (List<object?>)fields["GIDL"]!);
    }

    [Fact]
    public void Heat2_TagsRoundTrip()
    {
        Assert.Equal("STIM", Heat2Reader.DecodeTag(Heat2Writer.EncodeTag("STIM")));
        Assert.Equal("GID", Heat2Reader.DecodeTag(Heat2Writer.EncodeTag("GID")));
    }

    [Fact]
    public void Heat2_ThrowsOnATruncatedReply()
    {
        var bytes = new Heat2Writer().String("NAME", "a long player name").ToArray();
        Assert.Throws<FormatException>(() => Heat2Reader.Read(bytes.AsSpan(0, bytes.Length - 4)));
    }

    [Fact]
    public void ReadPlayers_MapsTeamsStatesRankAndPing()
    {
        var reply = Heat2Reader.Read(FullGameData(42,
            Player("Alpha", 1001, team: 0, state: 4, rank: "150", latency: "88"),
            Player("Bravo", 1002, team: 1, state: 4, rank: "12", latency: "9999"),
            Player("Charlie", 1003, team: 1, state: 2, rank: "3", latency: "40"),
            Player("", 1004, team: 0, state: 4, rank: "1", latency: "1")));
        var players = BlazeRoster.ReadPlayers(reply, 42);
        Assert.Equal(3, players.Count);
        Assert.Equal(new BlazePlayer("Alpha", 1001, 1, 150, 88, BlazePlayerState.Playing), players[0]);
        Assert.Equal(new BlazePlayer("Bravo", 1002, 2, 12, null, BlazePlayerState.Playing), players[1]);
        Assert.Equal(new BlazePlayer("Charlie", 1003, 0, 3, 40, BlazePlayerState.Connecting), players[2]);
    }

    [Fact]
    public void ReadPlayers_MarksSpectatorSlots_AndGivesThemNoTeam()
    {
        var reply = Heat2Reader.Read(FullGameData(42,
            Player("Alpha", 1001, team: 0, state: 4, rank: "1", latency: "20"),
            Player("TVBot", 1002, team: 1, state: 4, rank: "0", latency: "0", slot: 2),
            Player("Observer", 1003, team: 0, state: 4, rank: "0", latency: "0", slot: 3)));
        var players = BlazeRoster.ReadPlayers(reply, 42);
        Assert.Equal(new[] { false, true, true }, players.Select(p => p.Spectator));
        Assert.Equal(new[] { 1, 0, 0 }, players.Select(p => p.Team));
    }

    [Fact]
    public void FromBlaze_ShowsSpectatorsInTheGameAsSpectating()
    {
        var players = ServerBrowser.FromBlaze([
            new BlazePlayer("TVBot", 1, 0, 0, null, BlazePlayerState.Playing) { Spectator = true },
            new BlazePlayer("Late", 2, 0, 0, null, BlazePlayerState.Connecting) { Spectator = true },
            new BlazePlayer("Alpha", 3, 1, 5, 20, BlazePlayerState.Playing)]);
        Assert.Equal(new[] { PlayerState.Spectating, PlayerState.Joining, PlayerState.Playing }, players.Select(p => p.State));
    }

    [Fact]
    public void BlazeServer_DoesNotCountSpectatorsAsPlayers()
    {
        var server = new BlazeServer(1, "g", "n", 64, [
            new BlazePlayer("TVBot", 1, 0, 0, null, BlazePlayerState.Playing) { Spectator = true },
            new BlazePlayer("Alpha", 2, 1, 0, null, BlazePlayerState.Playing)]);
        Assert.Equal((1, 1), (server.Playing, server.Spectators));
    }

    [Fact]
    public void ReadPlayers_IgnoresAnotherGame()
    {
        var reply = Heat2Reader.Read(FullGameData(7, Player("Alpha", 1, 0, 4, "1", "1")));
        Assert.Empty(BlazeRoster.ReadPlayers(reply, 42));
    }

    [Fact]
    public void FromBlaze_KeepsTeamRankAndPing()
    {
        var p = Assert.Single(ServerBrowser.FromBlaze([new BlazePlayer("Alpha", 1, 2, 150, 88, BlazePlayerState.Playing)]));
        Assert.Equal(("Alpha", 2, 150, (int?)88), (p.Name, p.Team, p.Rank, p.Ping));
    }

    [Fact]
    public void BlazeCandidates_PrefersTheConnectedThenTheActiveAccountAndSkipsRefusedOnes()
    {
        var accounts = new[]
        {
            new AccountSummary("1", "One", false, true),
            new AccountSummary("2", "Two", true, true),
            new AccountSummary("3", "Three", false, false, Renewable: true),
            new AccountSummary("4", "Expired", false, false),
            new AccountSummary("5", "Broken", false, true) { ReadError = "bad file" },
        };
        Assert.Equal(["3", "2", "1"], ServerBrowser.BlazeCandidates("3", "2", accounts, new HashSet<string>()));
        Assert.Equal(["1", "3"], ServerBrowser.BlazeCandidates(null, "2", accounts, new HashSet<string> { "2" }));
        Assert.Equal(["2", "1", "3"], ServerBrowser.BlazeCandidates("4", "2", accounts, new HashSet<string>()));
    }

    [Fact]
    public async Task WhileTheGameRuns_SnowDoesNotSignIn()
    {
        var asked = 0;
        using var roster = new BlazeRoster(BlazeRosterGame.Bf1, _ => { asked++; return Task.FromResult<string?>(null); }, () => true);
        Assert.Equal(BlazeRoster.GameRunning, (await Assert.ThrowsAsync<BlazeException>(() => roster.PlayersAsync(1))).ErrorCode);
        Assert.Equal(0, asked);
    }

    [Fact]
    public void ReadInstance_TakesHostAndPort()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <serverinstanceinfo><address member="0"><valu><hostname>diceprodblapp-09.ea.com</hostname><ip>1</ip><port>10553</port></valu></address><secure>1</secure></serverinstanceinfo>
            """;
        Assert.Equal(("diceprodblapp-09.ea.com", 10553), BlazeRedirector.ReadInstance(xml));
    }

    [Theory]
    [InlineData("<error><component>5</component><errorName>REDIRECTOR_NO_MATCHING_INSTANCE</errorName></error>")]
    [InlineData("<serverinstanceinfo><address><valu><hostname>blaze.example.com</hostname><port>10553</port></valu></address></serverinstanceinfo>")]
    [InlineData("<serverinstanceinfo><address><valu><hostname>a.ea.com</hostname><port>0</port></valu></address></serverinstanceinfo>")]
    [InlineData("not xml")]
    public void ReadInstance_RejectsErrorsAndForeignHosts(string xml) => Assert.Null(BlazeRedirector.ReadInstance(xml));

    private static byte[] FullGameData(long gameId, params byte[][] players)
    {
        var game = Concat(Field("GAME", 3), Field("GID", 0), VarInt(gameId), [0]);
        var roster = Concat(Field("PROS", 4), [3], VarInt(players.Length), Concat(players));
        return Concat(Field("LGAM", 4), [3], VarInt(1), game, roster, [0]);
    }

    private static byte[] Player(string name, long personaId, int team, int state, string rank, string latency, int slot = 0)
    {
        var attributes = Concat(Field("PATT", 5), [1, 1], VarInt(2), Str("latency"), Str(latency), Str("rank"), Str(rank));
        return Concat(Field("NAME", 1), Str(name), attributes, Field("PID", 0), VarInt(personaId),
            Field("SLOT", 0), VarInt(slot), Field("STAT", 0), VarInt(state), Field("TIDX", 0), VarInt(team), [0]);
    }

    private static byte[] Field(string tag, byte type) => Concat(Heat2Writer.EncodeTag(tag), [type]);

    private static byte[] Str(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return Concat(VarInt(bytes.Length + 1), bytes, [0]);
    }

    private static byte[] VarInt(long value)
    {
        var writer = new Heat2Writer().Int("X", value).ToArray();
        return writer[4..];
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
