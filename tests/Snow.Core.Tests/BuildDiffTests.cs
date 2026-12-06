using Snow.App;
using Snow.Content.Download;

namespace Snow.Core.Tests;

public class BuildDiffTests
{
    private static ZipEntry Entry(string name, uint crc) => new(name, crc, 8, 10, 10, 0);

    [Fact]
    public void Only_files_ea_changed_or_added_are_updated()
    {
        var before = new[] { Entry("BF1942.exe", 1), Entry("Mods/bf1942/Settings/Profile.con", 2), Entry("Mods/bf1942/Archives/game.rfa", 3) };
        var after = new[] { Entry("BF1942.exe", 9), Entry("Mods/bf1942/Settings/Profile.con", 2), Entry("Mods/bf1942/Archives/game.rfa", 3), Entry("new.dll", 4) };

        var changed = GameUpdates.ChangedBetweenBuilds(after, before, _ => true);

        Assert.Equal(["BF1942.exe", "new.dll"], changed.Select(e => e.Name));
    }

    [Fact]
    public void Files_missing_on_disk_are_fetched_even_when_unchanged()
    {
        var both = new[] { Entry("Mods/bf1942/Archives/game.rfa", 3) };

        var changed = GameUpdates.ChangedBetweenBuilds(both, both, _ => false);

        Assert.Single(changed);
    }

    [Fact]
    public void Path_separators_and_case_do_not_count_as_changes()
    {
        var before = new[] { Entry(@"mods\bf1942\Settings\Video.con", 5) };
        var after = new[] { Entry("Mods/bf1942/Settings/Video.con", 5) };

        Assert.Empty(GameUpdates.ChangedBetweenBuilds(after, before, _ => true));
    }
}
