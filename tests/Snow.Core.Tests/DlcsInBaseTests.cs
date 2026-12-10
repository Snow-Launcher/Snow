using Snow.App;
using Snow.Content.Download;
using Snow.Content.Library;
using Snow.Core.Game;

namespace Snow.Core.Tests;

public class DlcsInBaseTests
{
    private static ZipEntry Entry(string name, uint crc = 1) => new(name, crc, 8, 10, 10, 0);

    private static readonly ZipEntry[] CloseQuarters =
    [
        Entry("package.mft"), Entry("__Installer/installerdata.xml"), Entry("Data/Win32/Xp2Chunks.sb"),
        Entry(@"Data\Win32\Levels\XP2_Office\XP2_Office.sb"),
    ];

    [Fact]
    public void A_dlc_whose_files_the_game_ships_is_part_of_it_even_when_ea_changed_them()
    {
        var game = new[] { Entry("bf3.exe"), Entry("Data/Win32/Xp2Chunks.sb", 9), Entry("Data/Win32/Levels/XP2_Office/XP2_Office.sb", 9) };

        Assert.True(DlcsInBase.Covered(CloseQuarters, game));
    }

    [Fact]
    public void A_dlc_with_a_file_the_game_lacks_is_still_separate()
    {
        Assert.False(DlcsInBase.Covered(CloseQuarters, [Entry("bf3.exe"), Entry("Data/Win32/Xp2Chunks.sb")]));
    }

    [Fact]
    public void A_dlc_with_only_installer_files_is_never_part_of_the_game()
    {
        Assert.False(DlcsInBase.Covered([Entry("package.mft"), Entry("__Installer/installerdata.xml")], [Entry("package.mft")]));
    }

    [Fact]
    public void A_dlc_recorded_as_part_of_the_game_counts_as_installed_without_its_folder()
    {
        var game = Directory.CreateTempSubdirectory("snow-dlc-base-").FullName;
        try
        {
            var dlc = new DlcStatus(new OwnedGame("OFB-EAST:50631", "Close Quarters", true, "DIGITAL_EXTRA_CONTENT", null, null, "ACTIVE", ["PURCHASE"]),
                Path.Combine(game, "Update", "Xpack2"), false) { CheckFile = "Update/Xpack2/package.mft" };
            Assert.False(dlc.InstalledNow(game));

            InstalledBuild.RecordDlc(game, "OFB-EAST:50631", InstalledBuild.InBaseGame);

            var now = dlc.Refreshed(game);
            Assert.True(now.Installed);
            Assert.True(now.InBase);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }
}
