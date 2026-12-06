using Snow.Core.Game;

namespace Snow.App;

public static class UnfinishedUpdate
{
    public static bool Refuse(GameInstall install, IReporter reporter)
    {
        if (DownloadJobs.BlockingLaunch(install.Profile.Id, install.InstallDir) is { } busy)
        {
            reporter.Warn(DownloadJobs.BlockedText(busy, install.Profile.DisplayName));
            return true;
        }
        if (!install.UpdateUnfinished) return false;
        reporter.Warn($"{install.Profile.DisplayName}'s last update didn't finish, so its files are a mix of two versions. " +
                      $"Finish it first: snow update {install.Profile.Id}");
        return true;
    }
}
