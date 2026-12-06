using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class CloudSaveTests
{
    private const string Bf3 = """<saveFileCriteria> <include order="0">%Documents%/Battlefield 3/settings/</include> <include order="1">*.xml</include> </saveFileCriteria>""";
    private const string Bfh = """
        <saveFileCriteria>
        <exclude order="0">%Documents%/BFH/settings/*_profile</exclude>
        <include order="1">%Documents%/BFH/settings/</include>
        <include order="2">*.xml</include>
        </saveFileCriteria>
        """;
    private const string Bf4 = """<saveFileCriteria> <include order="0">*.xml</include> <include order="1">%Documents%/Battlefield 4/settings/*.xml</include> <include order="2">%Documents%/Battlefield 4/settings/PROFSAVE</include> <include order="3">%Documents%/Battlefield 4/settings/PROFSAVE_header</include> </saveFileCriteria>""";

    [Fact]
    public void FolderRuleCoversEverythingInIt()
    {
        var rules = CloudSaveRules.Parse(Bf3);
        Assert.True(rules.Covers("%Documents%/Battlefield 3/settings/PROF_SAVE_body"));
        Assert.True(rules.Covers("%Documents%/Battlefield 3/settings/sub/x"));
        Assert.False(rules.Covers("%Documents%/Battlefield 3/other.xml"));
        Assert.False(rules.Covers("%Documents%/Battlefield 3 Premium/settings/x"));
        Assert.Equal(new[] { "%Documents%/Battlefield 3/settings" }, rules.SearchFolders());
    }

    [Fact]
    public void FirstMatchingRuleDecides()
    {
        var rules = CloudSaveRules.Parse(Bfh);
        Assert.False(rules.Covers("%Documents%/BFH/settings/PROFSAVE_profile"));
        Assert.True(rules.Covers("%Documents%/BFH/settings/PROFSAVE_Someone"));
        Assert.True(rules.Covers("%Documents%/BFH/settings/meta.xml"));
    }

    [Fact]
    public void FileRulesMatchWithinTheFolderOnly()
    {
        var rules = CloudSaveRules.Parse(Bf4);
        Assert.True(rules.Covers("%Documents%/Battlefield 4/settings/meta.xml"));
        Assert.True(rules.Covers("%documents%/battlefield 4/settings/PROFSAVE"));
        Assert.False(rules.Covers("%Documents%/Battlefield 4/settings/PROFSAVE_profile"));
        Assert.False(rules.Covers("%Documents%/Battlefield 4/settings/old/meta.xml"));
        Assert.False(rules.Covers("meta.xml"));
        Assert.Equal(new[] { "%Documents%/Battlefield 4/settings" }, rules.SearchFolders());
    }

    [Fact]
    public void EmptyOrBrokenRulesCoverNothing()
    {
        Assert.True(CloudSaveRules.Parse("").IsEmpty);
        Assert.True(CloudSaveRules.Parse("<saveFileCriteria").IsEmpty);
        Assert.True(CloudSaveRules.Parse("<saveFileCriteria><include>*.xml</include></saveFileCriteria>").IsEmpty);
    }

    [Fact]
    public void ManifestRoundTrips()
    {
        const string xml = """<?xml version="1.0" encoding="UTF-8"?><manifest xmlns="http://origin.com/cloudsaves/manifest"><file href="content/1024000-fb78619f7f7cc9182f5f5a9c4099b6bc" size="1024000" md5="+3hhn398yRgvX1qcQJm2vA=="><localName created="2026-10-25T21:42:26Z" lastModified="2026-10-26T18:49:10Z">%Documents%/Battlefield 4/settings/PROFSAVE</localName></file></manifest>""";
        var files = CloudSaveManifest.Parse(xml);
        var f = Assert.Single(files);
        Assert.Equal(1024000, f.Size);
        Assert.Equal("%Documents%/Battlefield 4/settings/PROFSAVE", f.Path);
        Assert.Equal(new DateTimeOffset(2026, 10, 26, 18, 49, 10, TimeSpan.Zero), f.LastModified);
        Assert.Equal(xml, CloudSaveManifest.Write(files));
        Assert.Equal("content/1024000-fb78619f7f7cc9182f5f5a9c4099b6bc", CloudSaveManifest.ContentHref(1024000, Convert.FromBase64String(f.Md5)));
        Assert.Empty(CloudSaveManifest.Parse("<Error><Code>NoSuchKey</Code></Error>"));
    }

    private static readonly DateTimeOffset Old = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset New = Old.AddDays(1);

    [Theory]
    [InlineData("a", "a", null, SaveSide.Same, false)]
    [InlineData(null, "a", null, SaveSide.Cloud, false)]
    [InlineData("a", null, null, SaveSide.Local, false)]
    [InlineData("a", "b", "a", SaveSide.Cloud, false)]
    [InlineData("b", "a", "a", SaveSide.Local, false)]
    public void OneSidedChangesWin(string? local, string? cloud, string? synced, SaveSide winner, bool conflict) =>
        Assert.Equal((winner, conflict), CloudSaveSync.Decide(local, Old, cloud, Old, synced));

    [Fact]
    public void BothChangedTheNewerWins()
    {
        Assert.Equal((SaveSide.Local, true), CloudSaveSync.Decide("played", New, "old", Old, "base"));
        Assert.Equal((SaveSide.Cloud, true), CloudSaveSync.Decide("old", Old, "played elsewhere", New, "base"));
        Assert.Equal((SaveSide.Cloud, true), CloudSaveSync.Decide("x", null, "y", New, "base"));
        Assert.Equal((SaveSide.Cloud, true), CloudSaveSync.Decide("x", Old.AddSeconds(1), "y", Old, "base"));
    }

    [Fact]
    public void NeverSyncedAndDifferentIsYoursToChoose()
    {
        Assert.Equal((SaveSide.Choose, true), CloudSaveSync.Decide("fresh-defaults", New, "real", Old, null));
        Assert.Equal((SaveSide.Same, false), CloudSaveSync.Decide("same", New, "same", Old, null));
    }
}
