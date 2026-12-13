using System.Xml.Linq;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public sealed class InstalledBuildTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-build-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void ReadsTheInstallerDataVersion() =>
        Assert.Equal("1.8.2.48475", InstalledBuild.InstallerVersion(XDocument.Parse(
            "<DiPManifest><buildMetaData><gameVersion version=\"1.8.2.48475\" /></buildMetaData></DiPManifest>")));

    [Fact]
    public void OldFormatHasNoVersion() => Assert.Null(InstalledBuild.InstallerVersion(XDocument.Parse("<game version=\"1.0\"><metadata/></game>")));

    [Fact]
    public void NothingRecordedIsNothing()
    {
        Directory.CreateDirectory(_dir);
        Assert.Equal(new InstalledBuild.Info(null, null), InstalledBuild.Read(_dir));
    }

    [Fact]
    public void RecordedBuildRoundTrips()
    {
        InstalledBuild.Record(_dir, "/shift/x/build.zip", "1.2.3");
        Assert.Equal(new InstalledBuild.Info("/shift/x/build.zip", "1.2.3"), InstalledBuild.Read(_dir));
        InstalledBuild.Record(_dir, "/shift/y.zip", null);
        Assert.Equal(new InstalledBuild.Info("/shift/y.zip", null), InstalledBuild.Read(_dir));
    }

    private void GameSays(string version)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "__Installer"));
        File.WriteAllText(Path.Combine(_dir, "__Installer", "installerdata.xml"),
            $"<DiPManifest version=\"4.0\"><buildMetaData><gameVersion version=\"{version}\" /></buildMetaData></DiPManifest>");
    }

    private void RecordedWithoutTheGamesVersion(string build, string version)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "__Installer"));
        File.WriteAllLines(Path.Combine(_dir, InstalledBuild.RecordPath), ["build=" + build, "version=" + version]);
    }

    [Fact]
    public void AGameUpdatedBySteamHasTheVersionItSays()
    {
        GameSays("1.0");
        InstalledBuild.Record(_dir, "/old.zip", "1.0");
        Assert.Equal(new InstalledBuild.Info("/old.zip", "1.0"), InstalledBuild.Read(_dir));
        GameSays("2.0");
        Assert.Equal(new InstalledBuild.Info(null, "2.0"), InstalledBuild.Read(_dir));
    }

    [Fact]
    public void AnUnfinishedUpdateKeepsTheBuildItStartedFrom()
    {
        GameSays("1.0");
        InstalledBuild.Record(_dir, "/old.zip", "1.0");
        InstalledBuild.Begin(_dir, Work.Update);
        GameSays("2.0");
        Assert.Equal(new InstalledBuild.Info("/old.zip", "1.0", Work.Update), InstalledBuild.Read(_dir));
    }

    [Fact]
    public void ACatalogVersionUnlikeTheGamesOwnIsNoChange()
    {
        GameSays("1.0");
        InstalledBuild.Record(_dir, "/old.zip", "catalog 7");
        Assert.Equal(new InstalledBuild.Info("/old.zip", "catalog 7"), InstalledBuild.Read(_dir));
        Assert.False(InstalledBuild.CatchUp(_dir, "/live.zip", "1.0"));
    }

    [Fact]
    public void AnOlderRecordCatchesUpWhenTheGameIsAtTheLiveVersion()
    {
        RecordedWithoutTheGamesVersion("/old.zip", "1.0");
        GameSays("2.0");
        Assert.True(InstalledBuild.CatchUp(_dir, "/live.zip", "2.0"));
        Assert.Equal(new InstalledBuild.Info("/live.zip", "2.0"), InstalledBuild.Read(_dir));
        GameSays("3.0");
        Assert.Equal(new InstalledBuild.Info(null, "3.0"), InstalledBuild.Read(_dir));
    }

    [Theory]
    [InlineData("1.0", "2.0")]
    [InlineData("2.0", "2.0")]
    public void AnOlderRecordStaysWhenTheGameIsNotNewerThanIt(string game, string live)
    {
        RecordedWithoutTheGamesVersion("/old.zip", game);
        GameSays(game);
        Assert.False(InstalledBuild.CatchUp(_dir, "/live.zip", live));
        Assert.Equal("/old.zip", InstalledBuild.Read(_dir).BuildId);
    }
}

public class GameUninstallTests
{
    [Theory]
    [InlineData("\"C:\\Program Files (x86)\\Common Files\\EAInstaller\\BFH\\Cleanup.exe\" uninstall_game -autologging",
        "C:\\Program Files (x86)\\Common Files\\EAInstaller\\BFH\\Cleanup.exe", "uninstall_game -autologging")]
    [InlineData("C:\\Games\\X\\uninst.exe /S", "C:\\Games\\X\\uninst.exe", "/S")]
    [InlineData("C:\\Games\\X\\uninst.exe", "C:\\Games\\X\\uninst.exe", "")]
    public void SplitsTheUninstallCommand(string command, string exe, string arguments) =>
        Assert.Equal((exe, arguments), Snow.App.GameUninstall.SplitCommand(command));
}

public class GameMoveTests
{
    [Theory]
    [InlineData(@"Z:\home\me\Games\PvZ\", @"Z:\home\me\Games\PvZ", @"Z:\data\PvZ", @"Z:\data\PvZ\")]
    [InlineData("\"Z:\\home\\me\\Games\\PvZ\\Cleanup.exe\" uninstall_game", @"Z:\home\me\Games\PvZ", @"Z:\data\PvZ", "\"Z:\\data\\PvZ\\Cleanup.exe\" uninstall_game")]
    [InlineData(@"z:\HOME\me\games\pvz", @"Z:\home\me\Games\PvZ", @"Z:\data\PvZ", @"Z:\data\PvZ")]
    public void RewritesPathsInTheOldFolder(string value, string oldPath, string newPath, string expected) =>
        Assert.Equal(expected, Snow.App.GameMove.Replace(value, oldPath, newPath));

    [Theory]
    [InlineData(@"Z:\home\me\Games\PvZ Deluxe\x.exe")]
    [InlineData(@"C:\Program Files\Other")]
    [InlineData("Plants vs. Zombies")]
    public void LeavesOtherValuesAlone(string value) => Assert.Null(Snow.App.GameMove.Replace(value, @"Z:\home\me\Games\PvZ", @"Z:\data\PvZ"));

    [Fact]
    public void FreeSpaceIsKnownForAFolderThatDoesNotExistYet() =>
        Assert.True(Snow.App.DiskSpace.FreeSpace(Path.Combine(Path.GetTempPath(), "snow-no-such", "deeper")) > 0);
}
