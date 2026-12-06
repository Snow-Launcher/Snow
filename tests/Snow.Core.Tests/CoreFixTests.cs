using System.Text.Json;
using System.Xml.Linq;
using Snow.Core.Auth;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public class CoreFixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-corefix-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string AccountsDir => Path.Combine(_dir, "accounts");

    [Fact]
    public async Task Account_tokens_roundtrip()
    {
        var store = new AccountStore(_dir);
        var expires = DateTimeOffset.UtcNow.AddHours(1);
        var original = new TokenSet("access-value", "refresh-value", expires);

        await store.SaveAsync(new StoredAccount("1", "Soldier", "42", original), CancellationToken.None);
        var loaded = await store.LoadAsync("1", CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.Equal(original.AccessToken, loaded!.Tokens.AccessToken);
        Assert.Equal(original.RefreshToken, loaded.Tokens.RefreshToken);
        Assert.Equal(original.ExpiresAtUtc.ToUnixTimeSeconds(), loaded.Tokens.ExpiresAtUtc.ToUnixTimeSeconds());
    }

    [LinuxOnlyFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Account_file_is_owner_only_even_over_a_loose_leftover_temp_file()
    {
        Directory.CreateDirectory(AccountsDir);
        var temp = Path.Combine(AccountsDir, "1.acct.tmp");
        await File.WriteAllTextAsync(temp, "old");
        File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        await new AccountStore(_dir).SaveAsync(
            new StoredAccount("1", null, null, new TokenSet("a", "r", DateTimeOffset.UtcNow)), CancellationToken.None);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(AccountsDir, "1.acct")));
    }

    [Fact]
    public async Task Unreadable_account_is_listed_with_its_error_instead_of_dropped()
    {
        var store = new AccountStore(_dir);
        await store.SaveAsync(new StoredAccount("1", "Good", "1", new TokenSet("a", "r", DateTimeOffset.UtcNow.AddHours(1))), CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(AccountsDir, "2.acct"), "{ not json");

        var list = await store.ListAsync(CancellationToken.None);

        Assert.Equal(2, list.Count);
        Assert.Null(list.Single(a => a.Id == "1").ReadError);
        Assert.Contains("2.acct", list.Single(a => a.Id == "2").ReadError);
        await Assert.ThrowsAsync<AccountUnreadableException>(() => store.LoadAsync("2", CancellationToken.None));
    }

    [LinuxOnlyFact]
    public async Task Legacy_tokens_are_imported_as_account_one()
    {
        Directory.CreateDirectory(_dir);
        var tokens = new TokenSet("legacy-access", "legacy-refresh", DateTimeOffset.UtcNow.AddHours(1));
        await File.WriteAllBytesAsync(Path.Combine(_dir, "tokens.bin"), JsonSerializer.SerializeToUtf8Bytes(tokens));
        var store = new AccountStore(_dir);

        var active = await store.GetActiveAsync(CancellationToken.None);

        Assert.Equal("1", active?.Id);
        Assert.Equal("legacy-access", active!.Tokens.AccessToken);
        Assert.Empty(store.Problems);
    }

    [Fact]
    public async Task Corrupt_legacy_tokens_are_reported_and_kept()
    {
        Directory.CreateDirectory(_dir);
        var legacy = Path.Combine(_dir, "tokens.bin");
        await File.WriteAllTextAsync(legacy, "garbage");
        var store = new AccountStore(_dir);

        var list = await store.ListAsync(CancellationToken.None);

        Assert.Empty(list);
        Assert.Single(store.Problems);
        Assert.Contains("tokens.bin", store.Problems[0]);
        Assert.True(File.Exists(legacy));
    }

    [Fact]
    public void Dip_manifest_finds_the_runtime_launcher()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "bf4.exe"), "");
        var manifest = XDocument.Parse("""
            <DiPManifest>
              <runtime>
                <launcher><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Battlefield 4\Install Dir]missing.exe</filePath></launcher>
                <launcher><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Battlefield 4\Install Dir]bf4.exe</filePath></launcher>
              </runtime>
              <touchup><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Battlefield 4\Install Dir]other.exe</filePath></touchup>
            </DiPManifest>
            """);

        var found = DipManifest.FindLauncher(_dir, InstallerManifest.Parse(manifest), "installerdata.xml");

        Assert.Equal(Path.Combine(_dir, "bf4.exe"), found.ExePath);
        Assert.Null(found.Problem);
    }

    [Fact]
    public void Dip_manifest_without_a_launcher_says_why()
    {
        Directory.CreateDirectory(_dir);
        var found = DipManifest.FindLauncher(_dir, InstallerManifest.Parse("<DiPManifest><runtime/></DiPManifest>"), "installerdata.xml");

        Assert.Null(found.ExePath);
        Assert.Contains("No launcher", found.Problem);
    }

    [Fact]
    public void Broken_dip_manifest_is_reported_not_swallowed()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "__Installer"));
        File.WriteAllText(Path.Combine(_dir, "__Installer", "installerdata.xml"), "<DiPManifest><runtime>");

        var found = DipManifest.FindLauncher(_dir);

        Assert.Null(found.ExePath);
        Assert.Contains("could not be read", found.Problem);
    }
}
