using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public sealed class LicenseChecksTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "snow-license-checks-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void APrefixWithoutDriveCHasNoIdentity() => Assert.Null(LicenseChecks.PrefixIdentity(_root));

    [Fact]
    public void APrefixKeepsItsIdentityAndARebuiltOneGetsANewOne()
    {
        Directory.CreateDirectory(Path.Combine(_root, "drive_c"));
        var first = LicenseChecks.PrefixIdentity(_root);
        Assert.NotNull(first);
        Assert.Equal(first, LicenseChecks.PrefixIdentity(_root));
        Directory.Delete(Path.Combine(_root, "drive_c"));
        Thread.Sleep(20);
        Directory.CreateDirectory(Path.Combine(_root, "drive_c"));
        Assert.NotEqual(first, LicenseChecks.PrefixIdentity(_root));
    }
}
