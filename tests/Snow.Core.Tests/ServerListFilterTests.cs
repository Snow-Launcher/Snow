using Snow.App;
using Snow.Content.Servers;

namespace Snow.Core.Tests;

public class ServerListFilterTests
{
    private static GameServer Server(string guid, int players = 10, int max = 64, string? map = "MP_Subway", string? mode = "ConquestLarge0",
        bool password = false, bool? ranked = true, bool? punkBuster = true, string? region = "EU") =>
        new("bf3", guid, "Server " + guid, "1.1.1.1", 25200, players, max, 0, map, Snow.Core.Game.MapNames.Of("bf3", map), mode, password,
            ranked, punkBuster, region, "DE", ServerSource.Bflist, Array.Empty<BflistPlayer>());

    private static bool Passes(GameServer server, ServerListFilter filter, IReadOnlySet<int>? ownedPacks = null) =>
        ServerListFilter.Matches(server, filter, ownedPacks);

    [Fact]
    public void AnEmptyFilterShowsEverything()
    {
        Assert.True(Passes(Server("a", players: 0), new ServerListFilter()));
        Assert.True(Passes(Server("a", ranked: null, punkBuster: null, region: null, mode: null, map: null), new ServerListFilter()));
        Assert.Equal(0, new ServerListFilter().Count);
    }

    [Fact]
    public void ModesAreMultiSelect()
    {
        var filter = new ServerListFilter { Modes = ["Conquest Large", "Rush Large"] };
        Assert.True(Passes(Server("a"), filter));
        Assert.True(Passes(Server("b", mode: "RushLarge0"), filter));
        Assert.False(Passes(Server("c", mode: "TeamDeathMatch0"), filter));
        Assert.False(Passes(Server("d", mode: null), filter));
    }

    [Fact]
    public void HiddenMapsAreHiddenAndTheRestShow()
    {
        var filter = new ServerListFilter { HiddenMaps = ["mp_subway"] };
        Assert.False(Passes(Server("a"), filter));
        Assert.True(Passes(Server("b", map: "MP_001"), filter));
        Assert.True(Passes(Server("c", map: null), filter));
    }

    [Fact]
    public void OnlyOwnedMapsHidesPacksYouDontHave_ButNotWhileTheListIsUnknown()
    {
        var filter = new ServerListFilter { OwnedMapsOnly = true };
        var owned = new HashSet<int> { 1 };
        Assert.True(Passes(Server("base"), filter, owned));
        Assert.True(Passes(Server("karkand", map: "XP1_001"), filter, owned));
        Assert.False(Passes(Server("closequarters", map: "XP2_Skybar"), filter, owned));
        Assert.True(Passes(Server("unknown", map: "XP2_Skybar"), filter, null));
        Assert.True(Passes(Server("off", map: "XP2_Skybar"), new ServerListFilter(), owned));
    }

    private static GameServer WithPings(string game, params int[] pings) => Server("bots", players: pings.Length) with
    {
        Game = game,
        PlayerList = pings.Select((ping, i) => new BflistPlayer($"P{i}", 1 + i % 2, 0, null, 0, 0, 0, ping)).ToList(),
    };

    [Fact]
    public void BotsAreNotCountedUnlessAskedFor()
    {
        var filter = new ServerListFilter();
        var mixed = WithPings("vu", 65535, 65535, 40, 0);
        Assert.Equal((2, 2), (mixed.Bots, mixed.People));
        Assert.Equal((2, 2), (mixed.WithoutBots().Players, mixed.WithoutBots().PlayerList.Count));
        Assert.True(Passes(mixed, filter));
        Assert.False(Passes(mixed, filter with { MinPlayers = 3 }));
        Assert.True(Passes(mixed, new ServerListFilter { CountBots = true, MinPlayers = 3 }));
        Assert.True(Passes(WithPings("vu", 65535, 65535), filter));
        Assert.False(Passes(WithPings("vu", 65535, 65535), filter with { HideEmpty = true }));
        Assert.True(Passes(WithPings("vu", 65535, 65535), new ServerListFilter { CountBots = true, HideEmpty = true }));
        Assert.Equal(1, new ServerListFilter { CountBots = true }.Count);
        Assert.NotEqual(new ServerListFilter { CountBots = true }, filter);
        Assert.Equal(("2 bots", null), (mixed.BotsText, WithPings("vu", 40).BotsText));
    }

    [Fact]
    public void PlayersStillConnectingToOtherGamesAreNotBots()
    {
        var bf4 = WithPings("bf4", 65535, 65535);
        Assert.Equal(0, bf4.Bots);
        Assert.True(Passes(bf4, new ServerListFilter { HideEmpty = true }));
        Assert.False(ServerPlayer.FromBflist("bf4", bf4.PlayerList[0]).Bot);
        var bot = ServerPlayer.FromBflist("vu", bf4.PlayerList[0]);
        Assert.True(bot.Bot);
        Assert.Null(bot.Ping);
        Assert.False(ServerPlayer.FromBflist("vu", bf4.PlayerList[0] with { Team = 0 }).Bot);
    }

    [Fact]
    public void PlayerCountsAndSizes()
    {
        Assert.False(Passes(Server("empty", players: 0), new ServerListFilter { HideEmpty = true }));
        Assert.False(Passes(Server("full", players: 64), new ServerListFilter { HideFull = true }));
        Assert.False(Passes(Server("few", players: 3), new ServerListFilter { MinPlayers = 8 }));
        Assert.True(Passes(Server("room", players: 60), new ServerListFilter { MinFree = 4 }));
        Assert.False(Passes(Server("tight", players: 62), new ServerListFilter { MinFree = 4 }));

        var sizes = new ServerListFilter { Sizes = [ServerSize.UpTo32, ServerSize.UpTo48] };
        Assert.True(Passes(Server("32", max: 32), sizes));
        Assert.True(Passes(Server("24", max: 24), sizes));
        Assert.True(Passes(Server("48", max: 48), sizes));
        Assert.False(Passes(Server("64", max: 64), sizes));
        Assert.False(Passes(Server("16", max: 16), sizes));
    }

    [Fact]
    public void RegionsMatchByTheirShownLabel()
    {
        var filter = new ServerListFilter { Regions = ["NA", "EU"] };
        Assert.True(Passes(Server("us", region: "NAm"), filter));
        Assert.True(Passes(Server("eu"), filter));
        Assert.False(Passes(Server("asia", region: "Asia"), filter));
        Assert.False(Passes(Server("none", region: null), filter));
    }

    [Fact]
    public void AnUnmeasuredPingStillShows()
    {
        var filter = new ServerListFilter { MaxPing = 100 };
        Assert.True(Passes(Server("a") with { Ping = 40 }, filter));
        Assert.False(Passes(Server("b") with { Ping = 140 }, filter));
        Assert.True(Passes(Server("c"), filter));
    }

    [Fact]
    public void SettingsAreAnyOnOrOff_AndUnknownOnlyFailsAChosenValue()
    {
        Assert.True(Passes(Server("a", ranked: null), new ServerListFilter()));
        Assert.False(Passes(Server("a", ranked: null), new ServerListFilter { Ranked = true }));
        Assert.True(Passes(Server("b", ranked: false), new ServerListFilter { Ranked = false }));
        Assert.False(Passes(Server("c", password: true), new ServerListFilter { Password = false }));
        Assert.True(Passes(Server("c", password: true), new ServerListFilter { Password = true }));
        Assert.False(Passes(Server("d"), new ServerListFilter { Password = true }));
        Assert.False(Passes(Server("e", punkBuster: true), new ServerListFilter { PunkBuster = false }));
        Assert.True(Passes(Server("f") with { FairFight = true }, new ServerListFilter { FairFight = true }));
        Assert.False(Passes(Server("g") with { FairFight = false }, new ServerListFilter { FairFight = true }));
    }

    [Fact]
    public void TickRatesAndPresets()
    {
        var ticks = new ServerListFilter { TickRates = [60, 120] };
        Assert.True(Passes(Server("a") with { TickRate = 60 }, ticks));
        Assert.False(Passes(Server("b") with { TickRate = 30 }, ticks));
        Assert.False(Passes(Server("c"), ticks));
        Assert.True(Passes(Server("c"), new ServerListFilter()));

        var presets = new ServerListFilter { Presets = ["Hardcore"] };
        Assert.True(Passes(Server("hc") with { Preset = "Hardcore" }, presets));
        Assert.False(Passes(Server("normal") with { Preset = "Normal" }, presets));
    }

    [Fact]
    public void FriendsOnly()
    {
        var filter = new ServerListFilter { FriendsOnly = true };
        Assert.False(Passes(Server("a"), filter));
        Assert.True(Passes(Server("b") with { Friends = ["Mango"] }, filter));
    }

    [Fact]
    public void FiltersWithTheSameChoicesAreEqual_AndCountWhatIsOn()
    {
        var one = new ServerListFilter { Modes = ["Rush"], Sizes = [ServerSize.Over48], HideEmpty = true };
        var two = new ServerListFilter { Modes = new List<string> { "Rush" }, Sizes = new List<ServerSize> { ServerSize.Over48 }, HideEmpty = true };
        Assert.Equal(one, two);
        Assert.NotEqual(one, two with { Modes = ["Conquest"] });
        Assert.Equal(3, one.Count);
    }

    [Fact]
    public void TheOldSharedFilterMovesIntoOneGame()
    {
        var shared = new SharedServerFilter { HideEmpty = true, HidePassword = true, RankedOnly = true, Region = "EU", Mode = "Rush", Map = "Operation Métro", MaxPing = 100 };
        var moved = shared.ForGame("bf3");
        Assert.True(moved.HideEmpty);
        Assert.Equal(false, moved.Password);
        Assert.Equal(true, moved.Ranked);
        Assert.Equal(["EU"], moved.Regions);
        Assert.Equal(["Rush"], moved.Modes);
        Assert.Equal(100, moved.MaxPing);
        Assert.DoesNotContain("MP_Subway", moved.HiddenMaps);
        Assert.Contains("MP_001", moved.HiddenMaps);
        Assert.Empty(new SharedServerFilter { Map = "Some mod map" }.ForGame("vu").HiddenMaps);
    }

    [Fact]
    public void PerGameFiltersSurviveTheSettingsFile_AndTheOldOneStillReads()
    {
        var store = TempSettings.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, """{ "serverFilter": { "hideEmpty": true, "mode": "Rush" } }""");
        Assert.Equal("Rush", store.Load().ServerFilterForAllGames?.Mode);

        var filter = new ServerListFilter { Modes = ["Rush"], Sizes = [ServerSize.UpTo16], TickRates = [60], Ranked = false, Sort = ServerSort.Ping };
        store.Save(store.Load() with { ServerFilterForAllGames = null, ServerFilters = new() { ["bf4"] = filter } });

        var read = store.Load();
        Assert.Null(read.ServerFilterForAllGames);
        Assert.Equal(filter, read.ServerFilters["bf4"]);
    }

    [Fact]
    public void SortingIsNotCountedAsAFilter()
    {
        Assert.Equal(0, new ServerListFilter { Sort = ServerSort.Name }.Count);
        Assert.NotEqual(new ServerListFilter(), new ServerListFilter { Sort = ServerSort.Name });
    }

    [Fact]
    public void MapPacksComeFromTheMapCode()
    {
        Assert.Null(Snow.Core.Game.MapNames.PackOf("MP_Subway"));
        Assert.Equal(0, Snow.Core.Game.MapNames.PackOf("XP0_Metro"));
        Assert.Equal(2, Snow.Core.Game.MapNames.PackOf("xp2_skybar"));
        Assert.Equal("Second Assault", Snow.Core.Game.MapNames.PackName("bf4", 0));
        Assert.Equal("Close Quarters", Snow.Core.Game.MapNames.PackName("vu", 2));
        Assert.Equal("DLC pack 25", Snow.Core.Game.MapNames.PackName("bfh", 25));
    }
}
