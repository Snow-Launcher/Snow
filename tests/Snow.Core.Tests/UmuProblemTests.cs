using Snow.Core.Platform;

namespace Snow.Core.Tests;

public sealed class UmuProblemTests
{
    [Fact]
    public void A_failed_ge_proton_download_is_explained()
    {
        string[] output =
        [
            "INFO: umu-launcher version 1.4.4",
            "ERROR: Environment variable not set or is empty: PROTONPATH",
            "Possible reason: GE-Proton or UMU-Proton not found in '/home/user/.local/share/Steam/compatibilitytools.d' or network error",
        ];

        Assert.Contains("GitHub's limit", Wine.UmuProblem(output));
    }

    [Fact]
    public void Another_umu_error_is_passed_on() =>
        Assert.Equal("Something else broke", Wine.UmuProblem(["INFO: hello", "ERROR: Something else broke"]));

    [Fact]
    public void Quiet_output_means_no_known_problem() =>
        Assert.Null(Wine.UmuProblem(["INFO: umu-launcher version 1.4.4", "fsync: up and running."]));
}
