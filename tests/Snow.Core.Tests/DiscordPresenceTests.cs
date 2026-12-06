using Snow.App;
using Snow.Content.Social.Presence;
using Xunit;

namespace Snow.Core.Tests;

public class DiscordPresenceTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ServerModeMapPlayersAndButton()
    {
        var a = DiscordPresence.Activity(new DiscordStatus(Start, "[HYENA]#2 SAME MAPS", "15158688-057e-4640-a892-c27f72ffc95e",
            "Conquest Large", "Caspian Border", 9, 32, null, "https://battlelog.battlefield.com/bf3/servers/show/pc/15158688-057e-4640-a892-c27f72ffc95e/"));
        Assert.Equal("[HYENA]#2 SAME MAPS", (string?)a["details"]);
        Assert.Equal("Conquest Large · Caspian Border", (string?)a["state"]);
        Assert.Equal(Start.ToUnixTimeSeconds(), (long?)a["timestamps"]!["start"]);
        Assert.Equal(9, (int?)a["party"]!["size"]![0]);
        Assert.Equal(32, (int?)a["party"]!["size"]![1]);
        Assert.Equal("Join server", (string?)a["buttons"]![0]!["label"]);
    }

    [Fact]
    public void ModeAndMapWinOverTheGamesWordsAndNothingIsInvented()
    {
        var withText = DiscordPresence.Activity(new DiscordStatus(Start, "Server", "id", "Conquest", "Shanghai", GameText: "Multiplayer: Conquest on Siege of Shanghai"));
        Assert.Equal("Conquest · Shanghai", (string?)withText["state"]);
        Assert.Null(withText["party"]);

        var onlyText = DiscordPresence.Activity(new DiscordStatus(Start, "Server", GameText: "Campaign"));
        Assert.Equal("Campaign", (string?)onlyText["state"]);

        var bare = DiscordPresence.Activity(new DiscordStatus(Start));
        Assert.Null(bare["details"]);
        Assert.Null(bare["state"]);
        Assert.Null(bare["buttons"]);

        var onlyMap = DiscordPresence.Activity(new DiscordStatus(Start, Map: "Caspian Border"));
        Assert.Equal("Caspian Border", (string?)onlyMap["details"]);
        Assert.Null(onlyMap["state"]);
    }

    [Fact]
    public void ButtonsOnlyForBattlelogServers()
    {
        Assert.Equal("https://battlelog.battlefield.com/bf4/servers/show/pc/44fdefff-9ee1-403a-ab03-f814db22c099/",
            DiscordPresence.BattlelogUrl(new SnowPlay("bf4", "44fdefff-9ee1-403a-ab03-f814db22c099")));
        Assert.Null(DiscordPresence.BattlelogUrl(new SnowPlay("vu", "44fdefff-9ee1-403a-ab03-f814db22c099")));
        Assert.Null(DiscordPresence.BattlelogUrl(new SnowPlay("bf4", "not a guid")));
        Assert.Null(DiscordPresence.BattlelogUrl(null));
    }

    [Fact]
    public void DiscordsGameListByExecutable()
    {
        const string json = """
            [{"id":"363431403469144064","name":"Battlefield 3","executables":[{"name":"bf3.exe","os":"win32","is_launcher":false}]},
             {"id":"1162076274622222346","name":"Battlefield 2042","executables":[{"name":"battlefield 2042/bf2042.exe","os":"win32"}]},
             {"id":"1","name":"Some launcher","executables":[{"name":"launcher.exe","os":"win32","is_launcher":true},{"name":"game","os":"linux"}]}]
            """;
        var table = DiscordGames.Parse(json);
        Assert.Equal("363431403469144064", table["bf3.exe"]);
        Assert.Equal("1162076274622222346", table["bf2042.exe"]);
        Assert.False(table.ContainsKey("launcher.exe"));
        Assert.False(table.ContainsKey("game"));
    }
}

public class LaunchActivityTests
{
    [Theory]
    [InlineData("-webMode SP -Origin_NoAppFocus -loginToken x", "Campaign")]
    [InlineData("-webMode COOP -requestState State_ClaimReservation", "Co-op")]
    [InlineData("-webMode MP -requestState State_ClaimReservation", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void WebModeSaysWhatIsPlayed(string? commandLine, string? activity) =>
        Assert.Equal(activity, LaunchService.ActivityOf(commandLine));
}
