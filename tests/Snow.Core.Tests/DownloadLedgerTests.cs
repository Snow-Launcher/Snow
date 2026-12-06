using Snow.App;

namespace Snow.Core.Tests;

public class DownloadLedgerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "snow-ledger-" + Guid.NewGuid());
    private readonly DownloadLedger _ledger;

    public DownloadLedgerTests()
    {
        Directory.CreateDirectory(_root);
        _ledger = new DownloadLedger(Path.Combine(_root, "job.files"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Game => Path.Combine(_root, "Battlefield 4");

    private string Write(string relative, int bytes = 10)
    {
        var path = Path.Combine(Game, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void Cancelling_deletes_what_the_download_wrote_and_the_folders_it_emptied()
    {
        _ledger.Record(Game, [@"Update\Xpack0\package.mft", @"Update\Xpack0\Data\Win32\a.sb"]);
        Write(@"Update\Xpack0\package.mft");
        Write(@"Update\Xpack0\Data\Win32\a.sb", 100);

        Assert.Equal(110, _ledger.BytesOnDisk());
        Assert.Empty(_ledger.DeleteFiles());

        Assert.False(Directory.Exists(Path.Combine(Game, "Update", "Xpack0")));
        Assert.False(File.Exists(_ledger.FilePath));
    }

    [Fact]
    public void Files_that_were_there_before_are_never_deleted()
    {
        var mine = Write(@"Update\Xpack1\package.mft");
        _ledger.Record(Game, [@"Update\Xpack1\package.mft", @"Update\Xpack0\package.mft"]);
        Write(@"Update\Xpack0\package.mft");

        _ledger.DeleteFiles();

        Assert.True(File.Exists(mine));
        Assert.True(Directory.Exists(Game));
        Assert.False(Directory.Exists(Path.Combine(Game, "Update", "Xpack0")));
    }

    [Fact]
    public void Paths_outside_the_game_folder_are_ignored()
    {
        var outside = Path.Combine(_root, "keep.txt");
        File.WriteAllText(outside, "x");
        File.Delete(outside);
        _ledger.Record(Game, [Path.Combine("..", "keep.txt")]);
        File.WriteAllText(outside, "x");

        _ledger.DeleteFiles();

        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void Files_that_were_never_downloaded_are_no_problem()
    {
        _ledger.Record(Game, [@"Data\Win32\never\cas.cat", "started.txt"]);
        Write("started.txt");

        Assert.Empty(_ledger.DeleteFiles());
        Assert.False(File.Exists(_ledger.FilePath));
    }

    [Fact]
    public void A_finished_download_forgets_its_files()
    {
        _ledger.Record(Game, ["a.txt"]);
        var file = Write("a.txt");

        _ledger.Forget();
        _ledger.DeleteFiles();

        Assert.True(File.Exists(file));
    }
}
