using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class Link2EaSchemeTests
{
    [Theory]
    [InlineData("link2ea://launchgame/1238810?platform=steam&theme=bfv", "1238810")]
    [InlineData("LINK2EA://launchgame/1222670", "1222670")]
    [InlineData("link2ea:launchgame/1238810", "1238810")]
    [InlineData("steam2ea://launchgame/1238810?platform=steam&theme=bfv", "1238810")]
    public void TheSteamAppIdComesFromALaunchLink(string link, string appId) =>
        Assert.Equal(appId, Link2EaScheme.SteamAppId(link));

    [Theory]
    [InlineData("link2ea://openstore/1238810")]
    [InlineData("snow://launch/bfv")]
    public void OtherLinksHaveNoSteamAppId(string link) => Assert.Null(Link2EaScheme.SteamAppId(link));

    [Fact]
    public void OnlyLink2EaLinksAreRecognised()
    {
        Assert.True(Link2EaScheme.IsLink("link2ea://launchgame/1"));
        Assert.True(Link2EaScheme.IsLink("steam2ea://launchgame/1"));
        Assert.False(Link2EaScheme.IsLink("snow://launch/bfv"));
    }

    [Theory]
    [InlineData(@"""C:\Users\me\AppData\Local\Programs\Snow\snow.exe"" ""%1""", @"C:\Users\me\AppData\Local\Programs\Snow\snow.exe")]
    [InlineData(@"C:\snow\snow.exe ""%1""", @"C:\snow\snow.exe")]
    [InlineData(@"C:\snow\snow.exe", @"C:\snow\snow.exe")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TheRegisteredProgramComesFromTheCommand(string? command, string? exe) =>
        Assert.Equal(exe, Link2EaScheme.CommandExe(command));

    [Fact]
    public void TheCommandSnowWritesReadsBackAsTheSameProgram()
    {
        var exe = @"C:\Users\me\Downloads\Snow Setup\snow.exe";
        Assert.Equal(exe, Link2EaScheme.CommandExe(Link2EaScheme.Command(exe)));
    }

    [Fact]
    public void OnlyTheInstalledCopyCountsAsIt()
    {
        var installed = @"C:\Users\me\AppData\Local\Programs\Snow\snow.exe";
        Assert.True(Link2EaScheme.SamePath(@"c:\users\ME\appdata\local\programs\snow\SNOW.exe", installed));
        Assert.False(Link2EaScheme.SamePath(@"C:\Users\me\Downloads\snow.exe", installed));
        Assert.False(Link2EaScheme.SamePath(null, installed));
    }

    [Theory]
    [InlineData(@"""C:\Snow\snow.exe"" ""%1""", true)]
    [InlineData(@"""C:\Program Files\Electronic Arts\EA Desktop\Link2EA.exe"" ""%1""", false)]
    [InlineData(null, false)]
    public void SnowsOwnRegistrationIsRecognisedForRelease(string? command, bool ours) =>
        Assert.Equal(ours, Link2EaScheme.IsSnowCommand(command));

    [Fact]
    public void A_link_nothing_can_open_is_claimed()
    {
        var unhandled = Link2EaScheme.Unhandled(_ => null, _ => true);
        Assert.Equal([Link2EaScheme.Scheme, Link2EaScheme.SteamScheme], unhandled);
    }

    [Fact]
    public void A_working_handler_is_left_alone()
    {
        var ea = @"""C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EASteamLauncher.exe"" ""%1""";
        Assert.Empty(Link2EaScheme.Unhandled(_ => ea, _ => true));
    }

    [Fact]
    public void A_handler_whose_program_is_gone_is_claimed()
    {
        var gone = @"""C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\Link2EA.exe"" ""%1""";
        var unhandled = Link2EaScheme.Unhandled(s => s == Link2EaScheme.Scheme ? gone : @"""C:\Snow\snow.exe"" ""%1""", exe => !exe.Contains("Link2EA"));
        Assert.Equal([Link2EaScheme.Scheme], unhandled);
    }
}
