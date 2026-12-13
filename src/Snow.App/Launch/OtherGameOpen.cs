using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

internal static class OtherGameOpen
{
    public static bool Refuse(GameInstall install, IReporter reporter)
    {
        if (GameLauncher.IsRunning(install.ExecutablePath) || SharedGameLock.HeldByOtherThan(install.ExecutablePath) is not { } other) return false;
        reporter.Warn($"{install.Profile.DisplayName} can't start while {other} is open: it would close again right away. Close that one first.");
        return true;
    }
}
