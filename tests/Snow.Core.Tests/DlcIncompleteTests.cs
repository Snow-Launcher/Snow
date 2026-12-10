using Snow.Core.Game;

namespace Snow.Core.Tests;

public class DlcIncompleteTests : IDisposable
{
    private readonly string _game = Path.Combine(Path.GetTempPath(), "snow-dlc-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_game)) Directory.Delete(_game, recursive: true);
    }

    [Fact]
    public void A_dlc_downloading_into_the_game_folder_leaves_the_others_complete()
    {
        InstalledBuild.MarkDlcIncomplete(_game, "OFB-EAST:109550761", true);

        Assert.False(InstalledBuild.IsDlcComplete(_game, "OFB-EAST:109550761"));
        Assert.True(InstalledBuild.IsDlcComplete(_game, "OFB-EAST:109550763"));
    }

    [Fact]
    public void A_finished_dlc_is_complete_again()
    {
        InstalledBuild.MarkDlcIncomplete(_game, "OFB-EAST:109550761", true);
        InstalledBuild.MarkDlcIncomplete(_game, "OFB-EAST:109550761", false);

        Assert.True(InstalledBuild.IsDlcComplete(_game, "OFB-EAST:109550761"));
    }

    [Fact]
    public void A_dlc_from_elsewhere_counts_even_when_snow_recorded_the_others()
    {
        InstalledBuild.RecordDlc(_game, "Origin.OFR.50.0000824", "/shift/havana/xp1.zip");

        Assert.True(InstalledBuild.IsDlcComplete(_game, "Origin.OFR.50.0000826"));
    }
}
