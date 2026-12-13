using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record LaunchTools(IWineEnvironment Wine, InstallLocator Locator, PrefixSetup Prefix, LaunchLanguage Language,
    LaunchProfiles Profiles, LsxAccountFactory LsxAccounts, ISettingsStore Settings)
{
    public string? ShowInSteamAs(GameInstall install) =>
        OperatingSystem.IsWindows() && !Wine.IsNeeded && Settings.Load().LaunchViaSteam(install.Profile.Id) ? SteamCopy.AppId(install.InstallDir) : null;

    public async Task StartSteamAsync(GameInstall install, IReporter reporter, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || ShowInSteamAs(install) is null) return;
        var problem = await SteamStart.EnsureAsync(() =>
        {
            reporter.Info("Starting Steam first, so it shows the game and its overlay works ...");
            (reporter as IJoinReporter)?.Join(new JoinUpdate(JoinStage.StartingSteam, null, null));
        }, cancellationToken).ConfigureAwait(false);
        if (problem is not null) reporter.Warn($"{install.Profile.DisplayName} starts without Steam's status and overlay: {problem}.");
    }

    public static void Report(Snow.Core.Battlelog.GameLaunchResult launched, IReporter reporter)
    {
        foreach (var note in launched.Notes) reporter.Info(note);
        foreach (var warning in launched.Warnings) reporter.Warn(warning);
    }

    public void WarnIfSetUpElsewhere(GameInstall install, IReporter reporter)
    {
        if (!install.NeedsSetup) return;
        reporter.Warn($"{install.Profile.DisplayName} isn't set up in the Wine prefix it uses now ({Wine.Prefix}): its license, registry entry and PunkBuster " +
                      $"live in another one. If it doesn't start, set it up on its page in Snow, or run: snow setup {install.Profile.Id}");
    }
}
