using Snow.App;
using Snow.Content.Download;
using Snow.Core.Game;

namespace Snow.Core.Tests;

public class DroppedFilesTests
{
    private static ZipEntry Entry(string name) => new(name, 1, 8, 10, 10, 0);

    private static InstallerManifest Manifest(string patching) =>
        InstallerManifest.Parse($"<game gameVersion=\"1\" manifestVersion=\"2.1\"><patching>{patching}</patching></game>");

    [Fact]
    public void Files_the_old_build_had_and_the_new_one_lacks_are_dropped()
    {
        var before = new[] { Entry("bf3.exe"), Entry(@"Update\Patch\Data\cas_01.cas"), Entry("Engine.BuildInfo_Win32_Retail_dll.dll") };
        var after = new[] { Entry("BF3.exe"), Entry("Data/Win32/Xp1Chunks.sb") };

        Assert.Equal(["Update/Patch/Data/cas_01.cas", "Engine.BuildInfo_Win32_Retail_dll.dll"], DroppedFiles.Find(before, after, null, []));
    }

    [Fact]
    public void Files_the_old_build_never_had_are_left_alone()
    {
        var before = new[] { Entry("bf3.exe") };

        Assert.Empty(DroppedFiles.Find(before, [Entry("bf3.exe")], null, ["__Installer/snow-build.txt", "pb/pbcl.dll", "d3d11.dll"]));
    }

    [Fact]
    public void The_three_newest_released_older_builds_stand_in_for_an_unknown_one()
    {
        static Snow.Content.Library.GameBuild Build(string id, string? date, string? type = null) => new(id, type, null, date);

        var older = GameUpdates.OlderBuilds([Build("2013", "2013-01-01"), Build("live", "2026-12-10", "LIVE"), Build("never", null),
            Build("2016", "2016-01-01"), Build("2015", "2015-09-08"), Build("2014", "2014-01-01")]);

        Assert.Equal(["2016", "2015", "2014"], older.Select(b => b.BuildId));
    }

    [Fact]
    public void Files_the_manifest_keeps_are_never_dropped()
    {
        var manifest = Manifest("<ignore>/system.cfg</ignore>");

        Assert.Empty(DroppedFiles.Find([Entry("system.cfg")], [], manifest, []));
    }

    [Fact]
    public void Manifest_deletes_cover_files_and_whole_folders_on_disk_but_not_the_new_build()
    {
        var manifest = Manifest("<delete>/Game/Bin/EAWebKit.dll</delete><delete>/data/launcher</delete><delete>/Game/Bin/Core/msvcp100.dll</delete>");
        var onDisk = new[] { "Game/Bin/EAWebKit.dll", "data/launcher/run.exe", "data/launcher/x/y.dll", "data/launcher2.txt", "Game/Bin/Core/msvcp100.dll" };

        var dropped = DroppedFiles.Find(null, [Entry(@"Game\Bin\Core\msvcp100.dll")], manifest, onDisk);

        Assert.Equal(["Game/Bin/EAWebKit.dll", "data/launcher/run.exe", "data/launcher/x/y.dll"], dropped);
    }

    [Fact]
    public void Removing_deletes_the_files_and_folders_left_empty_and_nothing_outside_the_game()
    {
        var root = Directory.CreateTempSubdirectory("snow-dropped-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            foreach (var file in new[] { "Update/Patch/Data/cas.cat", "Update/Patch/package.mft", "Update/Xpack2/package.mft", "bf3.exe" })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(game, file))!);
                File.WriteAllText(Path.Combine(game, file), "x");
            }
            File.WriteAllText(Path.Combine(root, "outside.txt"), "x");

            var removed = DroppedFiles.Remove(game, ["Update/Patch/Data/cas.cat", "Update/Patch/package.mft", "../outside.txt", "missing.dll"], NullReporter.Instance);

            Assert.Equal(2, removed);
            Assert.False(Directory.Exists(Path.Combine(game, "Update/Patch")));
            Assert.True(File.Exists(Path.Combine(game, "Update/Xpack2/package.mft")));
            Assert.True(File.Exists(Path.Combine(game, "bf3.exe")));
            Assert.True(File.Exists(Path.Combine(root, "outside.txt")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
