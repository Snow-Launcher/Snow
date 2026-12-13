using Snow.Content.Library;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public sealed class BuildChoiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-pin-" + Guid.NewGuid().ToString("N"));

    private static readonly GameBuild[] Builds =
    [
        new("/shift/havana/b_3.zip", null, "1.0.0.2", "2015-06-16T08:43:00.000Z"),
        new("/shift/havana/b_live.zip", "LIVE", "1.4.0.11", "2026-12-10T10:00:00.000Z"),
        new("/shift/havana/b_2.zip", null, "1.0.0.2", "2015-04-28T07:00:00.000Z"),
        new("/p/bf4/BF4_v99470.zip", null, null, "2014-01-13T09:00:00.000Z"),
    ];

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("live", "b_live.zip")]
    [InlineData("1.4.0.11", "b_live.zip")]
    [InlineData("v99470", "BF4_v99470.zip")]
    [InlineData("/shift/havana/b_2.zip", "b_2.zip")]
    public void One_build_is_found(string wanted, string name) => Assert.Equal(name, BuildChoice.ShortId(Assert.Single(BuildChoice.Find(Builds, wanted))));

    [Fact]
    public void A_version_several_builds_share_finds_them_all() => Assert.Equal(2, BuildChoice.Find(Builds, "1.0.0.2").Count);

    [Fact]
    public void The_same_file_under_two_paths_is_one_build() =>
        Assert.Single(BuildChoice.Find([new("/a/x.zip", null, "1", null), new("/b/x.zip", null, "1", null)], "1"));

    [Fact]
    public void An_unknown_build_finds_nothing() => Assert.Empty(BuildChoice.Find(Builds, "9.9"));

    [Fact]
    public void The_pin_outlives_updates_until_it_is_removed()
    {
        InstalledBuild.Record(_dir, "/new.zip", "2");
        InstalledBuild.Begin(_dir, Work.Update);
        InstalledBuild.Pin(_dir, "/old.zip");
        Assert.Equal(new InstalledBuild.Info("/new.zip", "2", Work.Update, "/old.zip"), InstalledBuild.Read(_dir));

        InstalledBuild.Record(_dir, "/old.zip", "1");
        Assert.Equal(new InstalledBuild.Info("/old.zip", "1", null, "/old.zip"), InstalledBuild.Read(_dir));

        InstalledBuild.Pin(_dir, null);
        Assert.Equal(new InstalledBuild.Info("/old.zip", "1"), InstalledBuild.Read(_dir));
    }
}
