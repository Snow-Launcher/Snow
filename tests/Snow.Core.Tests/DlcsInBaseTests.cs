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

    private static void AddMap(string game, string map, bool whole = true)
    {
        var dir = Directory.CreateDirectory(Path.Combine(game, "Data", "Win32", "Levels", map)).FullName;
        File.WriteAllText(Path.Combine(dir, map + ".toc"), "");
        if (whole) File.WriteAllText(Path.Combine(dir, map + ".sb"), "");
    }

    [Theory]
    [InlineData("bf3", false)]
    [InlineData("bf4", true)]
    public void Old_bf3_expansion_folders_go_when_the_new_build_has_their_maps(string id, bool kept)
    {
        var game = Directory.CreateTempSubdirectory("snow-old-packs-").FullName;
        try
        {
            string[] build = ["bf3.exe", "Data/Win32/Levels/XP5_002/XP5_002.toc", @"Data\Win32\Levels\XP5_002\XP5_002.sb", "Data/Win32/Levels/XP4_FD/XP4_FD.toc"];
            foreach (var pack in new[] { 4, 5 })
            {
                var levels = Directory.CreateDirectory(Path.Combine(game, "Update", $"Xpack{pack}", "Data")).FullName;
                File.WriteAllText(Path.Combine(levels, "cas.cat"), "x");
            }

            DlcsInBase.RemoveOldBf3Packs(new GameProfile(id, "Battlefield", "", "", "", "", "", "", ""), game, build, NullReporter.Instance);

            Assert.Equal(kept, Directory.Exists(Path.Combine(game, "Update", "Xpack5")));
            Assert.True(Directory.Exists(Path.Combine(game, "Update", "Xpack4")));

            string[] both = [.. build, "Data/Win32/Levels/XP4_FD/XP4_FD.sb"];
            DlcsInBase.RemoveOldBf3Packs(new GameProfile(id, "Battlefield", "", "", "", "", "", "", ""), game, both, NullReporter.Instance);
            Assert.Equal(kept, Directory.Exists(Path.Combine(game, "Update")));
        }
        finally { Directory.Delete(game, recursive: true); }
    }

    [Fact]
    public void A_dlc_whose_maps_are_in_the_games_own_data_is_part_of_it_without_a_record()
    {
        var game = Directory.CreateTempSubdirectory("snow-dlc-maps-").FullName;
        try
        {
            DlcStatus Dlc(int pack) => new(new OwnedGame($"OFB-EAST:{pack}", $"Pack {pack}", true, "DIGITAL_EXTRA_CONTENT", null, null, "ACTIVE", ["PURCHASE"]),
                Path.Combine(game, "Update", $"Xpack{pack}"), false) { CheckFile = $@"Update\Xpack{pack}\package.mft" };
            AddMap(game, "MP_001");
            Assert.Empty(BaseGameMaps.Packs(game));
            Assert.False(Dlc(5).Refreshed(game).Installed);

            AddMap(game, "XP5_002");
            AddMap(game, "XP4_FD", whole: false);

            Assert.True(BaseGameMaps.Has(game, "XP5_002"));
            Assert.False(BaseGameMaps.Has(game, "XP4_FD"));
            Assert.Equal([5], BaseGameMaps.Packs(game));
            Assert.True(Dlc(5).Refreshed(game) is { Installed: true, InBase: true });
            Assert.False(Dlc(4).Refreshed(game).Installed);
            Assert.False(Dlc(5).Refreshed(game).HasOldCopy);

            Directory.CreateDirectory(Path.Combine(game, "Update", "Xpack5"));
            Directory.CreateDirectory(Path.Combine(game, "Update", "Xpack4"));
            Assert.True(Dlc(5).Refreshed(game).HasOldCopy);
            Assert.False(Dlc(4).Refreshed(game).HasOldCopy);
            Assert.False((Dlc(5) with { Dir = game }).Refreshed(game).HasOldCopy);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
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
