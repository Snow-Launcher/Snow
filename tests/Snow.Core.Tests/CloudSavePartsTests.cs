using System.Text;
using Snow.App;
using Snow.Core.Game;
using Xunit;

namespace Snow.Core.Tests;

public sealed class CloudSavePartsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void TheLastSyncIsRememberedPerGame()
    {
        var store = new CloudSaveStore(_dir);
        store.SaveState("bf4", new Dictionary<string, string> { ["%Documents%/Battlefield 4/settings/PROFSAVE"] = "md5==" });

        var state = store.LoadState("bf4");

        Assert.Equal("md5==", state["%documents%/battlefield 4/settings/profsave"]);
        Assert.Empty(store.LoadState("bf3"));
    }

    [Fact]
    public void ABrokenStateFileCountsAsNeverSynced()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "bf4.json"), "{ not json");
        Assert.Empty(new CloudSaveStore(_dir).LoadState("bf4"));
    }

    [Fact]
    public void OneSyncsBackupsGoInOneFolder()
    {
        var store = new CloudSaveStore(_dir);
        string? folder = null;
        store.BackupBytes("bf4", "%Documents%/Battlefield 4/settings/PROFSAVE", [1, 2, 3], ref folder);
        var first = folder;
        store.BackupBytes("bf4", "%Documents%/Battlefield 4/settings/PROFSAVE_profile", [4], ref folder);

        Assert.Equal(first, folder);
        Assert.StartsWith(Path.Combine(_dir, "backups", "bf4"), folder);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(folder!, "Documents", "Battlefield 4", "settings", "PROFSAVE")));
    }

    [Fact]
    public void AFileIsWrittenWholeWithItsTime()
    {
        var file = Path.Combine(_dir, "saves", "PROFSAVE");
        var time = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        CloudSaveStore.WriteWhole(file, [9, 9], time);

        Assert.Equal([9, 9], File.ReadAllBytes(file));
        Assert.Equal(time.UtcDateTime, File.GetLastWriteTimeUtc(file));
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public async Task ADownloadMustMatchItsMd5PlainOrGzipped()
    {
        var bytes = Encoding.UTF8.GetBytes("a save file");
#pragma warning disable CA5351
        var md5 = Convert.ToBase64String(System.Security.Cryptography.MD5.HashData(bytes));
#pragma warning restore CA5351

        Assert.Equal(bytes, await CloudSyncClient.IntactAsync(bytes, md5, CancellationToken.None));
        Assert.Equal(bytes, await CloudSyncClient.IntactAsync(CloudSyncClient.Gzip(bytes), md5, CancellationToken.None));
        Assert.Null(await CloudSyncClient.IntactAsync(Encoding.UTF8.GetBytes("something else"), md5, CancellationToken.None));
    }

    private static ComparedSave Compared(string path, SaveSide winner, string? local, string? cloud) =>
        new(new CloudSaveEntry(path, "C:/saves/" + path, local is null ? null : 1, null, cloud is null ? null : 1, null, winner, winner == SaveSide.Choose),
            local, cloud is null ? null : new CloudSaveFile("href", 1, cloud, path, null, null));

    [Fact]
    public void APushRemembersOnlyWhatItUploadedAndWhatWasAlreadyEqual()
    {
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["newer-in-cloud"] = "old==", ["undecided"] = "older==" };
        var compared = new[]
        {
            Compared("changed-here", SaveSide.Local, "mine==", "theirs=="),
            Compared("equal", SaveSide.Same, "same==", "same=="),
            Compared("newer-in-cloud", SaveSide.Cloud, "old==", "new=="),
            Compared("undecided", SaveSide.Choose, "a==", "b=="),
        };

        CloudSaves.MarkPushed(state, [new CloudSaveFile("href", 1, "mine==", "changed-here", null, null)], compared);

        Assert.Equal("mine==", state["changed-here"]);
        Assert.Equal("same==", state["equal"]);
        Assert.Equal("old==", state["newer-in-cloud"]);
        Assert.Equal("older==", state["undecided"]);
    }

    [Fact]
    public void ACloudFileThePushSkippedStillWinsTheNextPull()
    {
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["profsave"] = "old==" };

        CloudSaves.MarkPushed(state, [], [Compared("profsave", SaveSide.Cloud, "old==", "new==")]);

        Assert.Equal(SaveSide.Cloud, CloudSaveSync.Decide("old==", null, "new==", null, state["profsave"]).Winner);
    }
}
