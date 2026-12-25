using Snow.Core.Battlelog;
using Snow.Core.Game;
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
        var isVu = string.Equals(installDir, VeniceUnleashed.ClientDir, StringComparison.OrdinalIgnoreCase);
        bool IsRunning() => isVu ? VeniceUnleashed.IsRunning : GameLauncher.IsAnyRunningUnder(installDir);
        if (!IsRunning()) return CloseResult.NotRunning;
        var servers = isVu ? VeniceUnleashed.ServerPids() : [];
        if (force) GameProcesses.TerminateUnder(installDir, force: true, servers);
        else if (OperatingSystem.IsWindows()) GameProcesses.CloseWindowsUnder(installDir, servers);
        else GameProcesses.TerminateUnder(installDir, force: false, servers);

        var until = DateTime.UtcNow + (force ? ForceWait : AskWait);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(Poll, cancellationToken).ConfigureAwait(false);
            if (!IsRunning()) return CloseResult.Closed;
        }
        return CloseResult.StillRunning;
    }
}
