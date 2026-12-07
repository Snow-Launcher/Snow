using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class ServerPasswordStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-pw-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "server-passwords.bin");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void A_remembered_password_survives_a_restart()
    {
        new ServerPasswordStore(FilePath).Remember("bf4", "abc-123", "pass word+1");

        var again = new ServerPasswordStore(FilePath);

        Assert.Equal("pass word+1", again.Find("bf4", "abc-123"));
        Assert.Equal("pass word+1", again.Find("BF4", "ABC-123"));
        Assert.Null(again.Find("bf3", "abc-123"));
    }

    [Fact]
    public void A_new_password_replaces_the_old_one_and_empty_ones_are_ignored()
    {
        var store = new ServerPasswordStore(FilePath);
        store.Remember("bf3", "g", "old");
        store.Remember("bf3", "g", "new");
        store.Remember("bf3", "g", "");

        Assert.Equal("new", new ServerPasswordStore(FilePath).Find("bf3", "g"));
    }

    [Fact]
    public void An_unreadable_file_means_no_saved_passwords()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "not json");

        Assert.Null(new ServerPasswordStore(FilePath).Find("bf4", "g"));
    }

    [LinuxOnlyFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Only_the_user_can_read_the_file()
    {
        new ServerPasswordStore(FilePath).Remember("bf4", "g", "secret");

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }
}
