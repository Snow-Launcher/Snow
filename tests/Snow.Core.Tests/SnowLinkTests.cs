using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class SnowLinkTests
{
    private const string Guid = "2e430b80-1a94-45c3-adb6-459d6e34c0fa";

    [Fact]
    public void Parses_game_then_join_with_guid()
    {
        var link = SnowLink.Parse($"snow://bf4/join/{Guid}");

        Assert.Equal("bf4", link.GameAlias);
        Assert.Equal(SnowAction.Join, link.Action);
        Assert.Equal(Guid, link.ServerGuid);
        Assert.Equal("soldier", link.Role);
    }

    [Fact]
    public void Parses_action_then_game_order()
    {
        var link = SnowLink.Parse($"snow://join/bfh/{Guid}");

        Assert.Equal("bfh", link.GameAlias);
        Assert.Equal(SnowAction.Join, link.Action);
        Assert.Equal(Guid, link.ServerGuid);
    }

    [Fact]
    public void Password_is_form_decoded_like_the_website_writes_it()
    {
        Assert.Equal("my pass", SnowLink.Parse($"snow://bf3/join/{Guid}?pw=my+pass").Password);
        Assert.Equal("a+b c&d", SnowLink.Parse($"snow://bf3/join/{Guid}?pw=a%2Bb%20c%26d").Password);
        Assert.Equal("p@ss #1&x", SnowLink.Parse($"snow://vu/join/189a943c75584c1399c65d351f7218e5?pw=p%40ss+%231%26x").Password);
    }

    [Fact]
    public void Launch_has_no_guid()
    {
        var link = SnowLink.Parse("snow://bfh/launch");

        Assert.Equal("bfh", link.GameAlias);
        Assert.Equal(SnowAction.Launch, link.Action);
        Assert.Null(link.ServerGuid);
    }

    [Fact]
    public void Defaults_to_join_when_guid_present_and_launch_otherwise()
    {
        Assert.Equal(SnowAction.Join, SnowLink.Parse($"snow://bf3/{Guid}").Action);
        Assert.Equal(SnowAction.Launch, SnowLink.Parse("snow://bf4").Action);
    }

    [Fact]
    public void Parses_password_and_role()
    {
        var link = SnowLink.Parse($"snow://bf3/join/{Guid}?pw=123&role=commander");

        Assert.Equal("123", link.Password);
        Assert.Equal("commander", link.Role);
    }

    [Fact]
    public void Lowercases_guid_and_url_decodes_password()
    {
        var link = SnowLink.Parse($"snow://bf3/join/{Guid.ToUpperInvariant()}?pw=a%20b");

        Assert.Equal(Guid, link.ServerGuid);
        Assert.Equal("a b", link.Password);
    }

    [Fact]
    public void Throws_without_a_game()
    {
        Assert.Throws<InvalidOperationException>(() => SnowLink.Parse($"snow://join/{Guid}"));
    }

    [Theory]
    [InlineData("snow://bf4/launch", true)]
    [InlineData("bf3join://x", false)]
    [InlineData("qrc:///y", false)]
    [InlineData("join", false)]
    public void IsLink_detects_scheme(string arg, bool expected)
    {
        Assert.Equal(expected, SnowScheme.IsLink(arg));
    }

    [Fact]
    public void SquadJoinsAFriendsSquad()
    {
        var link = SnowLink.Parse($"snow://bf4/join/{Guid}?squad=783086198");
        Assert.Equal(SnowAction.Join, link.Action);
        Assert.Equal("783086198", link.SquadPersonaId);
        Assert.Null(SnowLink.Parse($"snow://bf4/join/{Guid}?squad=x;rm").SquadPersonaId);
    }

    [Fact]
    public void VeniceUnleashedServers()
    {
        var link = SnowLink.Parse($"snow://vu/join/{Guid}?pw=secret");
        Assert.Equal("vu", link.GameAlias);
        Assert.Equal(Guid, link.ServerGuid);
        Assert.Equal("secret", link.Password);
    }

    [Fact]
    public void VuIdsHaveNoDashes()
    {
        var link = SnowLink.Parse("snow://vu/join/5e5c9b31f2604f099c2ef6abc37b8d98");
        Assert.Equal("5e5c9b31f2604f099c2ef6abc37b8d98", link.ServerGuid);
        Assert.Equal(SnowAction.Join, link.Action);
    }

    [Fact]
    public void BattlefieldVLinksOnlyLaunch()
    {
        Assert.Equal(SnowAction.Launch, SnowLink.Parse("snow://bfv").Action);
        var refused = Assert.Throws<InvalidOperationException>(() => SnowLink.Parse("snow://bfv/join/15158688-057e-4640-a892-c27f72ffc95e"));
        Assert.Contains("Battlefield V", refused.Message);
        Assert.Throws<InvalidOperationException>(() => SnowLink.Parse("snow://bfv/15158688-057e-4640-a892-c27f72ffc95e"));
    }
}
