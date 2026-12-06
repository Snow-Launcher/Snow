using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public sealed class PrefixResetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "snow-prefix-reset-" + Guid.NewGuid().ToString("N"));

    public PrefixResetTests() => Directory.CreateDirectory(Path.Combine(_root, "umu", "drive_c"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Prefix => Path.Combine(_root, "umu");

    [Fact]
    public void ResettableWhenNothingIsInsideOrRunning() =>
        Assert.Null(PrefixReset.Problem(Prefix, [("Battlefield 4", Path.Combine(_root, "Battlefield 4"))], []));

    [Fact]
    public void RefusesWhenAGameIsInstalledInside()
    {
        var problem = PrefixReset.Problem(Prefix, [("Battlefield 3", Path.Combine(Prefix, "drive_c", "Program Files", "Battlefield 3"))], []);
        Assert.Contains("Battlefield 3 is installed inside", problem);
    }

    [Fact]
    public void RefusesWhileSomethingRunsInIt() =>
        Assert.Contains("still run", PrefixReset.Problem(Prefix, [], [4242]));

    [Fact]
    public void RefusesAMissingPrefixAndTheHomeFolder()
    {
        Assert.Contains("no prefix", PrefixReset.Problem(Path.Combine(_root, "missing"), [], []));
        Assert.Contains("isn't a prefix", PrefixReset.Problem(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), [], []));
    }

    [Fact]
    public void MovesThePrefixAsideNextToIt()
    {
        var now = new DateTime(2026, 12, 5, 0, 30, 0);
        var backup = PrefixReset.MoveAside(Prefix, now);
        Assert.Equal(Path.Combine(_root, "umu-old-20261205-003000"), backup);
        Assert.False(Directory.Exists(Prefix));
        Assert.True(Directory.Exists(Path.Combine(backup, "drive_c")));
        Directory.CreateDirectory(Prefix);
        Assert.Equal(backup + "-2", PrefixReset.BackupPath(Prefix, now));
    }

    [Fact]
    public void SeesWineAndProtonPrefixesInAnEnvironment()
    {
        Assert.True(PrefixReset.UsesPrefix(["HOME=/home/a", "WINEPREFIX=" + Prefix + "/"], Prefix));
        Assert.True(PrefixReset.UsesPrefix(["STEAM_COMPAT_DATA_PATH=" + _root], Path.Combine(_root, "pfx")));
        Assert.False(PrefixReset.UsesPrefix(["WINEPREFIX=" + Prefix + "-other"], Prefix));
    }
}
