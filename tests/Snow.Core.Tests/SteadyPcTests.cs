using Snow.App;
using Snow.Core.Platform;

namespace Snow.Core.Tests;

public sealed class SteadyPcTests : IDisposable
{
    private readonly string _prefix = Directory.CreateTempSubdirectory("snow-prefix").FullName;

    private string DriveC => Path.Combine(_prefix, "drive_c");

    public void Dispose() => Directory.Delete(_prefix, recursive: true);

    [Fact]
    public void A_new_folder_in_drive_c_does_not_change_the_install_date()
    {
        Directory.CreateDirectory(DriveC);
        var first = new DateTime(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(DriveC, first);
        Assert.Null(WineInstallDate.Keep(_prefix));
        Assert.Equal(first, Directory.GetLastWriteTimeUtc(DriveC));

        Directory.CreateDirectory(Path.Combine(DriveC, "Intel"));
        Assert.NotEqual(first, Directory.GetLastWriteTimeUtc(DriveC));
        Assert.Null(WineInstallDate.Keep(_prefix));
        Assert.Equal(first, Directory.GetLastWriteTimeUtc(DriveC));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("9223372036854775807")]
    public void A_damaged_record_is_replaced_by_the_current_date(string damaged)
    {
        Directory.CreateDirectory(DriveC);
        var current = new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(DriveC, current);
        File.WriteAllText(Path.Combine(_prefix, "snow-install-date"), damaged);
        Assert.Null(WineInstallDate.Keep(_prefix));
        Assert.Equal(current, Directory.GetLastWriteTimeUtc(DriveC));
        Assert.Equal(current.Ticks.ToString(CultureInfo.InvariantCulture), File.ReadAllText(Path.Combine(_prefix, "snow-install-date")));
    }

    [Fact]
    public void Nothing_is_written_without_a_prefix()
    {
        Assert.Null(WineInstallDate.Keep(_prefix));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_prefix));
    }

    [Theory]
    [InlineData(1u, 0, false)]
    [InlineData(2u, 0, true)]
    [InlineData(3u, 0, true)]
    [InlineData(4u, 0, false)]
    [InlineData(3u, 1, false)]
    [InlineData(3u, null, false)]
    public void Only_games_that_hash_the_adapter_warn_without_a_monitor(uint version, int? monitors, bool warns) =>
        Assert.Equal(warns, ActivationService.NoMonitorWarning("Battlefield 4", version, monitors) is not null);
}
