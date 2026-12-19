using Snow.App;
using Snow.Content.Servers;
using Xunit;

namespace Snow.Core.Tests;

public class BattlelogServerListTests
{
    private const string Server = """
        {"guid":"AAA-1","name":"Metro 24/7","ip":"1.2.3.4","port":25200,"map":"MP_Subway","mapMode":"64","hasPassword":1,
         "ranked":1,"punkbuster":0,"region":16,"country":"de",
         "slots":{"1":{"current":3,"max":20},"2":{"current":60,"max":64},"4":{"current":1,"max":2},"8":{"current":2,"max":4}}}
        """;

    [Fact]
    public void ParsesGetServers()
    {
        var s = Assert.Single(BattlelogServerList.Parse($$"""{"type":"success","data":[{{Server}}]}"""));
        Assert.Equal(("AAA-1", 60, 64, 3, 2), (s.Guid, s.Players, s.MaxPlayers, s.Queue, s.Spectators));
        Assert.Equal((1, 2), s.Commanders);
        Assert.True(s.Password);
        Assert.Equal(("64", 16, "DE"), (s.ModeCode, s.RegionCode, s.Country));
    }

    [Fact]
    public void ParsesABrowserPage()
    {
        Assert.Single(BattlelogServerList.Parse($$$"""{"globalContext":{"servers":[{{{Server}}}]},"context":{"servers":[]}}"""));
        Assert.Single(BattlelogServerList.Parse($$$"""{"context":{"servers":[{{{Server}}}]}}"""));
    }

    [Theory]
    [InlineData("""{"partial":true,"location":"/bf4/servers/pc/"}""")]
    [InlineData("Internal Server Error")]
    [InlineData("""{"type":"error","message":"NOT_FOUND","data":{}}""")]
    public void AnythingElseIsEmpty(string json)
    {
        Assert.Empty(BattlelogServerList.Parse(json));
        Assert.Null(BattlelogServerList.TryParse(json));
    }

    [Fact]
    public void AnEmptyListIsNotAFailure() => Assert.Empty(BattlelogServerList.TryParse("""{"type":"success","data":[]}""")!);

    [Fact]
    public void CommandersDoNotFillSoldierSlots()
    {
        var s = Assert.Single(BattlelogServerList.Parse("""
            {"data":[{"guid":"BBB-2","slots":{"2":{"current":62,"max":64},"4":{"current":2,"max":2}}}]}
            """));
        Assert.Equal((62, 64), (s.Players, s.MaxPlayers));
    }

    [Theory]
    [InlineData("137438953472", "SquadObliteration")]
    [InlineData("2097152", "Obliteration")]
    [InlineData("4194304", null)]
    public void Bf4ModeNames(string code, string? name) => Assert.Equal(name, BattlelogServerList.Bf4ModeName(code));

    private static string Page(int offset, int count) =>
        "{\"data\":[" + string.Join(",", Enumerable.Range(offset, count).Select(i => $$"""{"guid":"G-{{i}}"}""")) + "]}";

    private static string Bf4List(int offset) => offset < 300 ? Page(offset, 60) : offset == 300 ? Page(offset, 10) : """{"data":[]}""";

    [Fact]
    public async Task AFailedPageIsRetriedAndDoesNotEndTheList()
    {
        var calls = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        var servers = await BattlelogServerList.ReadPagesAsync(offset =>
            Task.FromResult(calls.AddOrUpdate(offset, 1, (_, n) => n + 1) == 1 && offset == 60 ? "<html>Bad Gateway</html>"
                : Bf4List(offset)), CancellationToken.None);
        Assert.Equal(310, servers.Count);
        Assert.Equal(2, calls[60]);
    }

    [Fact]
    public async Task APageThatFailsTwiceIsSkipped()
    {
        var servers = await BattlelogServerList.ReadPagesAsync(offset =>
            Task.FromResult(offset == 60 ? "Internal Server Error" : Bf4List(offset)), CancellationToken.None);
        Assert.Equal(250, servers.Count);
        Assert.DoesNotContain(servers, s => s.Guid == "G-60");
        Assert.Contains(servers, s => s.Guid == "G-309");
    }

    [Fact]
    public async Task AShortPageEndsTheList()
    {
        var asked = new System.Collections.Concurrent.ConcurrentBag<int>();
        var servers = await BattlelogServerList.ReadPagesAsync(offset =>
        {
            asked.Add(offset);
            return Task.FromResult(offset == 0 ? Page(0, 60) : offset == 60 ? Page(60, 5) : """{"data":[]}""");
        }, CancellationToken.None);
        Assert.Equal(65, servers.Count);
        Assert.DoesNotContain(asked, o => o >= 240);
    }
}

public class ServerBrowserTests
{
    [Fact]
    public void ServersWithoutAGuidAreKnownByAddress_AndCantBeJoined()
    {
        var merged = ServerBrowser.Merge("bf4", new[] { Bf("") with { Ip = "2.2.2.2", Port = 25300 }, Bf("g") }, Array.Empty<BattlelogListedServer>());
        var noGuid = merged.Single(s => s.IdKind == ServerIdKind.Address);
        Assert.Equal(("2.2.2.2:25300", (string?)null, false), (noGuid.Id, noGuid.Guid, ServerBrowser.CanJoin(noGuid)));
        var withGuid = merged.Single(s => s.Id == "g");
        Assert.Equal(("g", true), (withGuid.Guid, ServerBrowser.CanJoin(withGuid)));
    }

    [Theory]
    [InlineData("1.2.3.4:25200", ServerIdKind.Address)]
    [InlineData("11630729290914", ServerIdKind.GameId)]
    [InlineData("e180d642-f6b1-42fe-9a87-03c07d5bb82a", ServerIdKind.Guid)]
    public void KindOf_TellsIdsApart(string id, ServerIdKind kind) => Assert.Equal(kind, ServerBrowser.KindOf(id));

    [Fact]
    public void PlayerIndex_MatchesByPersonaIdFirst_NameOnlyWhenAnIdIsMissing()
    {
        var index = new PlayerIndex(new[]
        {
            new ServerPlayer("Alpha", 0, null, 0, 0, 0, null) { PersonaId = "1", ClanTag = "A" },
            new ServerPlayer("Bravo", 0, null, 0, 0, 0, null) { PersonaId = "2", ClanTag = "B" },
            new ServerPlayer("Charlie", 0, null, 0, 0, 0, null) { ClanTag = "C" },
        });
        Assert.Equal("A", index.Find(new ServerPlayer("Renamed", 1, null, 0, 0, 0, null) { PersonaId = "1" })!.ClanTag);
        Assert.Equal("B", index.Find(new ServerPlayer("bravo", 1, null, 0, 0, 0, null))!.ClanTag);
        Assert.Null(index.Find(new ServerPlayer("Bravo", 1, null, 0, 0, 0, null) { PersonaId = "99" }));
        Assert.Equal("C", index.Find(new ServerPlayer("Charlie", 1, null, 0, 0, 0, null) { PersonaId = "3" })!.ClanTag);
    }

    [Theory]
    [InlineData(1, 0, PlayerState.Playing)]
    [InlineData(0, 0, PlayerState.Joining)]
    [InlineData(0, 1, PlayerState.Spectating)]
    [InlineData(1, 2, PlayerState.Commander)]
    public void PlayerState_FollowsTeamAndType(int team, int type, PlayerState state) =>
        Assert.Equal(state, new ServerPlayer("x", team, null, 0, 0, 0, null, 0, type).State);

    [Fact]
    public void PlayerState_FromBlazeAndBattlelog()
    {
        var blaze = ServerBrowser.FromBlaze(new[]
        {
            new BlazePlayer("a", 1, 1, 10, 30, BlazePlayerState.Playing),
            new BlazePlayer("b", 2, 0, 10, null, BlazePlayerState.Reserved),
            new BlazePlayer("c", 3, 0, 10, null, BlazePlayerState.Queued),
            new BlazePlayer("d", 4, 0, 10, null, BlazePlayerState.Connecting),
        });
        Assert.Equal(new[] { PlayerState.Playing, PlayerState.Reserved, PlayerState.Queued, PlayerState.Joining }, blaze.Select(p => p.State));
        var roster = ServerBrowser.ReadPlayers("""{"players":[{"persona":{"personaName":"Zed","personaId":"5"}}]}""");
        Assert.Equal(PlayerState.TeamUnknown, Assert.Single(roster).State);
    }

    private static BflistServer Bf(string guid, string mode = "ConquestLarge", int players = 10, bool password = false) =>
        new(guid, "1.1.1.1", 25200, "bflist " + guid, players, 64, "MP_Subway", "Operation Métro", mode, password, true, true, "EU", "DE",
            Array.Empty<BflistPlayer>());

    private static BattlelogListedServer Bl(string guid, string mode = "64", bool password = false, string map = "MP_Subway", int players = 5) =>
        new(guid, "battlelog " + guid, "2.2.2.2", 25200, players, 64, 2, 0, map, mode, password, true, false, 1, "US");

    [Fact]
    public void MergesByGuid_BflistDetailsWin_BattlelogAddsQueueAndPassword()
    {
        var merged = ServerBrowser.Merge("bf3", new[] { Bf("a") }, new[] { Bl("A", password: true) });
        var s = Assert.Single(merged);
        Assert.Equal(("bflist a", 10, 2, true), (s.Name, s.Players, s.Queue, s.Password));
        Assert.Equal(ServerSource.Bflist | ServerSource.Battlelog, s.Sources);
    }

    [Fact]
    public void BattlelogOnlyServersLearnModeAndMapNamesFromSharedOnes()
    {
        var merged = ServerBrowser.Merge("bf3", new[] { Bf("a", mode: "SquadRush") }, new[] { Bl("a", mode: "4"), Bl("b", mode: "4"), Bl("c", mode: "99") });
        var b = merged.Single(s => s.Id == "b");
        Assert.Equal(("SquadRush", "Squad Rush", "Operation Métro", "NAm"), (b.Mode, b.ModeLabel, b.MapLabel, b.Region));
        Assert.Null(merged.Single(s => s.Id == "c").Mode);
        Assert.Equal(ServerSource.Battlelog, b.Sources);
    }

    [Fact]
    public void Bf4ModesHaveAFallbackTable() =>
        Assert.Equal("Conquest Large", ServerBrowser.Merge("bf4", Array.Empty<BflistServer>(), new[] { Bl("x", mode: "64") })[0].ModeLabel);

    [Fact]
    public void FilterHidesEmptyAndMatchesLoosely()
    {
        var list = ServerBrowser.Merge("bf4", new[] { Bf("a"), Bf("b", players: 0), Bf("c", mode: "RushLarge", password: true) }, Array.Empty<BattlelogListedServer>());
        Assert.Equal(new[] { "a", "c" }, ServerBrowser.Apply(list, new ServerFilter()).Select(s => s.Id));
        Assert.Equal(new[] { "c" }, ServerBrowser.Apply(list, new ServerFilter { Mode = "rush" }).Select(s => s.Id));
        Assert.Equal(new[] { "a", "b" }, ServerBrowser.Apply(list, new ServerFilter { IncludeEmpty = true, NoPassword = true }).Select(s => s.Id));
        Assert.Equal(3, ServerBrowser.Apply(list, new ServerFilter { IncludeEmpty = true, Map = "operation métro", Region = "eu" }).Count());
        Assert.Empty(ServerBrowser.Apply(list, new ServerFilter { MinFree = 60 }));
    }

    [Fact]
    public void FriendsComeFirst_ThenTheSort()
    {
        var list = ServerBrowser.Merge("bf4", new[] { Bf("full", players: 64), Bf("half", players: 32), Bf("few", players: 3) }, Array.Empty<BattlelogListedServer>())
            .Select(s => s.Id == "few" ? s with { Friends = new[] { "Tom" } } : s.Id == "half" ? s with { Ping = 10 } : s with { Ping = 90 });
        Assert.Equal(new[] { "few", "full", "half" }, ServerBrowser.Sort(list, ServerSort.Players).Select(s => s.Id));
        Assert.Equal(new[] { "few", "half", "full" }, ServerBrowser.Sort(list, ServerSort.Ping).Select(s => s.Id));
    }

    [Theory]
    [InlineData("ConquestLarge0", "Conquest Large")]
    [InlineData("TeamDeathMatch", "Team Death Match")]
    [InlineData("Domination", "Domination")]
    public void ModeLabels(string mode, string label) => Assert.Equal(label, ServerBrowser.Label(mode));

    [Fact]
    public void NamesLoseTheirPadding() => Assert.Equal("! ! AAA | 24/7", ServerBrowser.Tidy("!   !        AAA |  24/7  "));

    [Fact]
    public void ShowPageGivesPlainDescriptionAndRotation()
    {
        var rotation = new List<(string, string?)>();
        var (desc, message) = ServerBrowser.ReadShowPage("""
            {"context":{"server":{"extendedInfo":{"desc":"Join <a href=\"https://x\">our Discord</a> &amp; have fun","message":""},
             "maps":{"maps":[{"map":"MP_Siege","mapMode":"64"},{"map":"MP_Flooded","mapMode":"1"}]}}}}
            """, rotation);
        Assert.Equal("Join our Discord & have fun", desc);
        Assert.Null(message);
        Assert.Equal(new (string, string?)[] { ("MP_Siege", "64"), ("MP_Flooded", "1") }, rotation);
    }

    [Fact]
    public void PlayerNamesFromBattlelog() => Assert.Equal(new[] { "LaFuria", "Bob" }, ServerBrowser.ReadPlayerNames("""
        {"players":[{"persona":{"user":{"username":"LaFuria"}}},{"persona":{"personaName":"Bob"}},{"persona":null}]}
        """));

    [Fact]
    public void PlayersFromBattlelogCarrySoldierClanAndAccount()
    {
        var players = ServerBrowser.ReadPlayers("""
            {"players":[{"personaId":"855264628","persona":{"personaId":"855264628","personaName":"LehaSamoa","clanTag":"ESS",
              "user":{"username":"leha_ea","gravatarMd5":"ea83"}}}]}
            """);
        var p = Assert.Single(players);
        Assert.Equal("LehaSamoa", p.Name);
        Assert.Equal("855264628", p.PersonaId);
        Assert.Equal("ESS", p.ClanTag);
        Assert.Equal("leha_ea", p.AccountName);
        Assert.Equal(0, p.Team);
    }
}

[Collection("bookmarks")]
public sealed class ServerBookmarksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-bookmarks-" + Guid.NewGuid().ToString("N"));
    private readonly string _was = ServerBookmarks.Directory;

    public ServerBookmarksTests() => ServerBookmarks.Directory = _dir;

    public void Dispose()
    {
        ServerBookmarks.Directory = _was;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void FavouritesAddRenameRemove()
    {
        Assert.True(ServerBookmarks.AddFavorite("bf4", "g1", "One"));
        Assert.False(ServerBookmarks.AddFavorite("bf4", "G1", "One"));
        Assert.True(ServerBookmarks.AddFavorite("bf4", "g1", "Renamed"));
        Assert.Equal("Renamed", Assert.Single(ServerBookmarks.Favorites).Name);
        Assert.True(ServerBookmarks.RemoveFavorite("bf4", "g1"));
        Assert.Empty(ServerBookmarks.Favorites);
    }

    [Fact]
    public void RecentIsNewestFirst_KeepsNames_AndIsCapped()
    {
        ServerBookmarks.AddRecent("bf4", "a", "Alpha");
        for (var i = 0; i < 10; i++) ServerBookmarks.AddRecent("bf4", "x" + i, null);
        ServerBookmarks.AddRecent("bf4", "a", null);
        var recent = ServerBookmarks.Recent;
        Assert.Equal(11, recent.Count);
        Assert.Equal(("a", "Alpha"), (recent[0].Id, recent[0].Name));
        for (var i = 0; i < 20; i++) ServerBookmarks.AddRecent("bf4", "y" + i, null);
        Assert.Equal(15, ServerBookmarks.Recent.Count);
        Assert.Equal("y19", ServerBookmarks.Recent[0].Id);
    }

    [Fact]
    public void OldFavouriteFilesStillLoad_EntriesWithoutAnIdAreDropped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "servers.json"), """
            {"favorites":[{"game":"bf4","guid":"abc","name":"Alpha","at":"2026-12-01T10:00:00+01:00"},{"game":"bf4","guid":"","name":"Broken","at":"2026-12-01T10:00:00+01:00"}],
             "recent":[{"game":"bfv","guid":"11630729290914","name":"Official","at":"2026-12-01T10:00:00+01:00"}]}
            """);
        Assert.Equal(("abc", "Alpha"), (Assert.Single(ServerBookmarks.Favorites).Id, ServerBookmarks.Favorites[0].Name));
        Assert.Equal("11630729290914", Assert.Single(ServerBookmarks.Recent).Id);
        ServerBookmarks.AddFavorite("bf4", "def", "Delta");
        Assert.Contains("\"guid\": \"def\"", File.ReadAllText(Path.Combine(_dir, "servers.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void LastListRoundTrips()
    {
        var s = ServerBrowser.Merge("vu", new[] { new BflistServer("id1", "1.1.1.1", 1, "VU one", 1, 2, null, null, null, false, null, null, null, null, Array.Empty<BflistPlayer>()) },
            Array.Empty<BattlelogListedServer>())[0] with { Ping = 12 };
        ServerBookmarks.RememberList(new[] { s });
        Assert.Equal(("id1", "vu", 12), (ServerBookmarks.FromLastList(1)!.Id, ServerBookmarks.FromLastList(1)!.Game, ServerBookmarks.FromLastList(1)!.Ping));
        Assert.Null(ServerBookmarks.FromLastList(2));
    }

    [Fact]
    public void ReadRules_LabelsTheSettingsBattlelogGives()
    {
        var rules = ServerBrowser.ReadRules("""
            { "context": { "server": { "preset": 2, "tickRate": 60, "fairfight": 1,
              "settings": { "vgmc": 150, "vvsd": 35, "vkca": 1, "vffi": "0", "vtkk": 3, "vnit": 300, "vhud": 0, "zzzz": 7 } } } }
            """)!;
        Assert.Equal("Hardcore", rules.Preset);
        Assert.Equal(60, rules.TickRate);
        Assert.True(rules.FairFight);
        Assert.Equal(new[]
        {
            new ServerRule("Tickets", "150 %"), new ServerRule("Vehicle spawn delay", "35 %"), new ServerRule("Friendly fire", "Off"),
            new ServerRule("Kill cam", "On"), new ServerRule("HUD", "Off"), new ServerRule("Kick after team kills", "3"), new ServerRule("Idle kick", "5 min"),
        }, rules.Settings);
    }

    [Theory]
    [InlineData(45, "45 s")]
    [InlineData(300, "5 min")]
    [InlineData(150, "2 min 30 s")]
    [InlineData(5400, "1 h 30 min")]
    [InlineData(32400, "9 h")]
    public void Duration_ReadsAsTime(int seconds, string shown) => Assert.Equal(shown, ServerBrowser.Duration(seconds));
}
