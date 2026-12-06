using System.Text.Json;
using Snow.Core.Auth;
using Xunit;

namespace Snow.Core.Tests;

public class AccountStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly AccountStore _store;

    public AccountStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "snow-accts-" + Guid.NewGuid().ToString("N"));
        _store = new AccountStore(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static StoredAccount Account(string id, string? name = null, string? personaId = null) =>
        new(id, name, personaId, new TokenSet("access-" + id, "refresh-" + id, DateTimeOffset.UtcNow.AddHours(1)));

    [Fact]
    public async Task Save_then_load_roundtrips()
    {
        await _store.SaveAsync(Account("1", "Soldier1"), CancellationToken.None);

        var loaded = await _store.LoadAsync("1", CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.Equal("1", loaded!.Id);
        Assert.Equal("Soldier1", loaded.DisplayName);
        Assert.Equal("access-1", loaded.Tokens.AccessToken);
    }

    [Fact]
    public async Task Active_defaults_to_first_and_can_be_switched()
    {
        await _store.SaveAsync(Account("1"), CancellationToken.None);
        await _store.SaveAsync(Account("2"), CancellationToken.None);

        Assert.Equal("1", _store.GetActiveId());

        _store.SetActiveId("2");
        Assert.Equal("2", _store.GetActiveId());

        var active = await _store.GetActiveAsync(CancellationToken.None);
        Assert.Equal("2", active!.Id);
    }

    [Fact]
    public async Task List_marks_the_active_account()
    {
        await _store.SaveAsync(Account("1", "One"), CancellationToken.None);
        await _store.SaveAsync(Account("2", "Two"), CancellationToken.None);
        _store.SetActiveId("2");

        var list = await _store.ListAsync(CancellationToken.None);

        Assert.Equal(2, list.Count);
        Assert.True(list.Single(a => a.Id == "2").IsActive);
        Assert.False(list.Single(a => a.Id == "1").IsActive);
    }

    [Fact]
    public async Task Delete_active_repoints_to_a_remaining_account()
    {
        await _store.SaveAsync(Account("1"), CancellationToken.None);
        await _store.SaveAsync(Account("2"), CancellationToken.None);
        _store.SetActiveId("1");

        _store.Delete("1");

        Assert.Null(await _store.LoadAsync("1", CancellationToken.None));
        Assert.Equal("2", _store.GetActiveId());
    }

    [Fact]
    public async Task FindIdByPersonaId_matches_the_right_slot()
    {
        await _store.SaveAsync(Account("1", "One", personaId: "111"), CancellationToken.None);
        await _store.SaveAsync(Account("2", "Two", personaId: "222"), CancellationToken.None);

        Assert.Equal("2", await _store.FindIdByPersonaIdAsync("222", CancellationToken.None));
        Assert.Null(await _store.FindIdByPersonaIdAsync("999", CancellationToken.None));
    }

    [Fact]
    public async Task NextFreeSlot_skips_used_ids()
    {
        await _store.SaveAsync(Account("1"), CancellationToken.None);
        await _store.SaveAsync(Account("3"), CancellationToken.None);

        Assert.Equal("2", _store.NextFreeSlot());
    }

    [Fact]
    public async Task Legacy_token_file_is_imported_as_account_1()
    {
        Directory.CreateDirectory(_dir);
        var legacy = new TokenSet("legacy-access", "legacy-refresh", DateTimeOffset.UtcNow.AddHours(1));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(legacy);
        var data = OperatingSystem.IsWindows()
            ? System.Security.Cryptography.ProtectedData.Protect(bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser)
            : bytes;
        await File.WriteAllBytesAsync(Path.Combine(_dir, "tokens.bin"), data, CancellationToken.None);

        var active = await _store.GetActiveAsync(CancellationToken.None);

        Assert.NotNull(active);
        Assert.Equal("1", active!.Id);
        Assert.Equal("legacy-access", active.Tokens.AccessToken);
    }

    [Fact]
    public async Task Saved_account_is_owner_only_and_leaves_no_temp_file()
    {
        await _store.SaveAsync(Account("1"), CancellationToken.None);
        await _store.SaveAsync(Account("1", "Renamed"), CancellationToken.None);

        var accountsDir = Path.Combine(_dir, "accounts");
        Assert.Empty(Directory.GetFiles(accountsDir, "*.tmp"));
        Assert.Equal("Renamed", (await _store.LoadAsync("1", CancellationToken.None))!.DisplayName);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(Path.Combine(accountsDir, "1.acct")));
        }
    }
}
