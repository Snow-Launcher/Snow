using Snow.App;
using Snow.Content.Social.Presence;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class DiscordJoinsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 2, 0, 0, TimeSpan.Zero);
    private const string Server = "15158688-057e-4640-a892-c27f72ffc95e";

    [Fact]
    public void JoinableStatusCarriesTheSecretInsteadOfTheButton()
    {
        var a = DiscordPresence.Activity(new DiscordStatus(Start, "Server", Server, "Conquest", "Golmud", 9, 64, null,
            $"https://battlelog.battlefield.com/bf4/servers/show/pc/{Server}/") { JoinSecret = $"snow://bf4/join/{Server}" });
        Assert.Equal($"snow://bf4/join/{Server}", (string?)a["secrets"]!["join"]);
        Assert.True((bool?)a["instance"]);
        Assert.Null(a["buttons"]);
    }

    [Fact]
    public void NoSecretWithoutAParty()
    {
        var a = DiscordPresence.Activity(new DiscordStatus(Start, "Server", Server, JoinUrl: $"https://battlelog.battlefield.com/bf4/servers/show/pc/{Server}/")
            { JoinSecret = $"snow://bf4/join/{Server}" });
        Assert.Null(a["secrets"]);
        Assert.Equal("Join server", (string?)a["buttons"]![0]!["label"]);
    }

    [Fact]
    public void SecretOnlyForBattlelogGames()
    {
        Assert.Equal($"snow://bf3/join/{Server}", DiscordJoins.Secret(new SnowPlay("bf3", Server, "x")));
        Assert.Null(DiscordJoins.Secret(new SnowPlay("vu", Server, "x")));
        Assert.Null(DiscordJoins.Secret(new SnowPlay("bf4", "not-a-guid", "x")));
        Assert.Null(DiscordJoins.Secret(null));
    }

    [Fact]
    public void SecretsFromFriendsAreOnlyJoinsForTheGameDiscordStarted()
    {
        Assert.Equal(Server, DiscordJoins.Parse($"snow://bf4/join/{Server}", "bf4")!.ServerGuid);
        Assert.Null(DiscordJoins.Parse($"snow://bf4/join/{Server}?pw=secret", "bf4")!.Password);
        Assert.Null(DiscordJoins.Parse($"snow://bf3/join/{Server}", "bf4"));
        Assert.Null(DiscordJoins.Parse("snow://bf4/launch", "bf4"));
        Assert.Null(DiscordJoins.Parse($"https://example.com/bf4/join/{Server}", "bf4"));
        Assert.Null(DiscordJoins.Parse(null, "bf4"));
    }

    [Theory]
    [InlineData("discord-359510680459673610:///", true)]
    [InlineData("discord-359510680459673610://", true)]
    [InlineData("discord-abc:///", false)]
    [InlineData("discord-:///", false)]
    [InlineData("snow://bf4", false)]
    public void RecognisesDiscordLaunchLinks(string link, bool expected) => Assert.Equal(expected, DiscordLaunchScheme.IsLink(link));
}
