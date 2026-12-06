using Snow.Core.Battlelog;
using Snow.Core.Platform;

namespace Snow.App;

public enum CloseResult { NotRunning, Closed, StillRunning }

public static class GameClosing
{
    private static readonly TimeSpan AskWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ForceWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);

    public static async Task<CloseResult> CloseAsync(string installDir, bool force, CancellationToken cancellationToken = default)
    {
        if (!GameLauncher.IsAnyRunningUnder(installDir)) return CloseResult.NotRunning;
        if (force) GameProcesses.TerminateUnder(installDir, force: true);
        else if (OperatingSystem.IsWindows()) GameProcesses.CloseWindowsUnder(installDir);
        else GameProcesses.TerminateUnder(installDir, force: false);

        var until = DateTime.UtcNow + (force ? ForceWait : AskWait);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(Poll, cancellationToken).ConfigureAwait(false);
            if (!GameLauncher.IsAnyRunningUnder(installDir)) return CloseResult.Closed;
        }
        return CloseResult.StillRunning;
    }
}
