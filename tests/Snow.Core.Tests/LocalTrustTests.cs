using System.IO.Compression;
using Snow.Content.Install;
using Snow.LocalServer;
using Snow.LocalServer.Battlelog;

namespace Snow.Core.Tests;

public sealed class LocalTrustTests : IDisposable
{
    private const string ClientPathId = @"SOFTWARE\WOW6432Node\Origin|ClientPath";
    private const string InstallId = @"SOFTWARE\Electronic Arts\EA Desktop|InstallSuccessful";
    private const string NoOp = @"C:\windows\system32\conhost.exe";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-trust-" + Guid.NewGuid().ToString("N"));

    public LocalTrustTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("https://battlelog.battlefield.com", true)]
    [InlineData(null, false)]
    [InlineData("null", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("http://battlelog.battlefield.com", false)]
    [InlineData("https://battlelog.battlefield.com.evil.example", false)]
    [InlineData("https://battlelog.battlefield.com:8443", false)]
    public void KillgameAndLaunchesAreTakenOnlyFromBattlelog(string? origin, bool allowed) =>
        Assert.Equal(allowed, BattlelogServer.IsBattlelogOrigin(origin));

    [Fact]
    public void OnlyTheValuesSnowStubsAreRestored()
    {
        var entries = EaClientRedirect.RestorableEntries(new Dictionary<string, string?>
        {
            [ClientPathId] = @"C:\Program Files (x86)\Origin\Origin.exe",
            [InstallId] = "true",
            [@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run|Evil"] = @"C:\evil.exe",
            [@"SOFTWARE\WOW6432Node\Origin|EA Core"] = @"C:\evil.exe",
            ["no separator"] = "x",
        }, NoOp);

        Assert.Equal(2, entries.Count);
        Assert.Equal(@"C:\Program Files (x86)\Origin\Origin.exe", entries[ClientPathId]);
        Assert.Equal("true", entries[InstallId]);
    }

    [Fact]
    public void KeysMatchWhateverTheirCaseAndComeBackInSnowsSpelling()
    {
        var entries = EaClientRedirect.RestorableEntries(
        [
            new(ClientPathId.ToUpperInvariant(), @"C:\EA\EADesktop.exe"),
            new(ClientPathId.ToLowerInvariant(), @"C:\Other\Other.exe"),
            new(InstallId.ToLowerInvariant(), null),
        ], NoOp);

        Assert.Equal([InstallId, ClientPathId], entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(@"C:\EA\EADesktop.exe", entries[ClientPathId]);
        Assert.Null(entries[InstallId]);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe", @"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe")]
    [InlineData(null, null)]
    [InlineData(NoOp, null)]
    [InlineData(@"C:\Windows\System32\sdiagnhost.exe", null)]
    [InlineData(@"C:\evil.bat", null)]
    [InlineData(@"\\server\share\evil.exe", null)]
    [InlineData(@"evil.exe", null)]
    [InlineData(@"C:\a.exe"" --run C:\b.exe", null)]
    [InlineData("C:\\a\n.exe", null)]
    [InlineData(@"C:\a\b:stream.exe", null)]
    public void AClientPathIsRestoredOnlyAsAnAbsoluteExe(string? saved, string? restored) =>
        Assert.Equal(restored, EaClientRedirect.RestorableEntries(
            new Dictionary<string, string?> { [ClientPathId] = saved }, NoOp)[ClientPathId]);

    [Theory]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData(null, null)]
    [InlineData("1", null)]
    [InlineData(@"C:\evil.exe", null)]
    public void InstallSuccessfulIsRestoredOnlyAsAFlag(string? saved, string? restored) =>
        Assert.Equal(restored, EaClientRedirect.RestorableEntries(
            new Dictionary<string, string?> { [InstallId] = saved }, NoOp)[InstallId]);

    [Fact]
    public void PbSetupAppearsOnlyWhenFullyExtracted()
    {
        var zip = Path.Combine(_dir, "pbsetup.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("gui/pbsetup.exe").Open()))
            writer.Write("MZ");
        var exe = Path.Combine(_dir, "pbsetup.exe");

        PunkBuster.ExtractPbSetup(zip, exe);

        Assert.Equal("MZ", File.ReadAllText(exe));
        Assert.Equal(["pbsetup.exe", "pbsetup.zip"], Directory.GetFiles(_dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AZipWithoutPbSetupLeavesNothingBehind()
    {
        var zip = Path.Combine(_dir, "pbsetup.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            archive.CreateEntry("readme.txt");
        var exe = Path.Combine(_dir, "pbsetup.exe");

        Assert.Throws<InvalidDataException>(() => PunkBuster.ExtractPbSetup(zip, exe));

        Assert.Equal(["pbsetup.zip"], Directory.GetFiles(_dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ABrokenZipLeavesNothingBehind()
    {
        var zip = Path.Combine(_dir, "pbsetup.zip");
        File.WriteAllBytes(zip, [0x50, 0x4b, 0x03, 0x04, 0x14, 0x00]);
        var exe = Path.Combine(_dir, "pbsetup.exe");

        Assert.ThrowsAny<InvalidDataException>(() => PunkBuster.ExtractPbSetup(zip, exe));

        Assert.False(File.Exists(exe));
        Assert.False(File.Exists(exe + ".part"));
    }
}
