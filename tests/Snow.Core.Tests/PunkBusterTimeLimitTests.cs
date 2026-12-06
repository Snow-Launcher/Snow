using System.Diagnostics;
using Snow.Content.Install;

namespace Snow.Core.Tests;

public sealed class PunkBusterTimeLimitTests
{
    [LinuxOnlyFact]
    public async Task A_hanging_installer_is_stopped_after_the_time_limit()
    {
        using var process = Process.Start(new ProcessStartInfo("sleep", "30"))!;
        var leftoversStopped = false;

        var code = await PunkBuster.WaitOrStopAsync(process, TimeSpan.FromMilliseconds(300), () => leftoversStopped = true, CancellationToken.None);

        Assert.Null(code);
        Assert.True(leftoversStopped);
        Assert.True(process.WaitForExit(5000));
    }

    [LinuxOnlyFact]
    public async Task An_installer_that_finishes_reports_its_exit_code()
    {
        using var process = Process.Start(new ProcessStartInfo("sh", "-c \"exit 3\""))!;
        var leftoversStopped = false;

        var code = await PunkBuster.WaitOrStopAsync(process, TimeSpan.FromSeconds(30), () => leftoversStopped = true, CancellationToken.None);

        Assert.Equal(3, code);
        Assert.False(leftoversStopped);
    }
}
