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
