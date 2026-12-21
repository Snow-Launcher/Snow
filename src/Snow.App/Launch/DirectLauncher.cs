using Snow.Activation;
using Snow.Core.Battlelog;
using Snow.Core.Game;

namespace Snow.App;

internal sealed class DirectLauncher(LaunchContext context)
{
    private static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(8);

    public async Task<PreparedLaunch?> PrepareAsync(GameProfile profile, LaunchOptions options, IReporter reporter, CancellationToken cancellationToken)
    {
        using var wineScope = context.Wine.ForGame(profile.Id);
        var install = context.Locator.Locate(profile, options.InstallDir);
        if (install is null)
        {
            reporter.Warn($"{profile.DisplayName} install not found. Try: snow launch {profile.Id} <dir>");
            return null;
        }
        if (UnfinishedUpdate.Refuse(install, reporter) || OtherGameOpen.Refuse(install, reporter)) return null;
        context.Tools.WarnIfSetUpElsewhere(install, reporter);
        var account = await context.Session.GetAccountAsync(cancellationToken).ConfigureAwait(false);
        var (token, offline) = await context.Session.GetLaunchTokenAsync(cancellationToken).ConfigureAwait(false);
        if (account is null || token is null) { reporter.Warn(NotSignedInException.Hint); return null; }
        if (offline) reporter.Info("Offline: starting with your saved sign-in and license (games that need EA's servers won't get online).");

        if (!context.TryProfile(profile.Id, options.Profile, reporter, out var chosen)) return null;
        var steamAppId = options.SteamAppId ?? SteamCopy.AppId(install.InstallDir);
        if (steamAppId is not null) SteamCopy.Remember(steamAppId, profile.Id, install.InstallDir);
        if (install.ExecuteElevated && OperatingSystem.IsWindows())
            reporter.Warn($"{profile.DisplayName}'s manifest asks to run it as administrator; Snow starts it normally, since an elevated start would drop the EA sign-in it passes on.");
        return new PreparedLaunch(profile, install, new GameLaunchRequest
        {
            ExecutablePath = install.ExecutablePath,
            CommandLine = options.GameArgs is { Length: > 0 } gameArgs ? (install.LaunchParameters + " " + gameArgs).Trim() : install.LaunchParameters,
            AccessToken = token,
            PlayerName = account.DisplayName ?? "player",
            ContentId = profile.ContentId,
            OfferId = profile.OfferId,
            SteamAppId = steamAppId,
            ShowInSteamAs = OperatingSystem.IsWindows() && (options.FromSteam || context.Settings.LaunchViaSteam(profile.Id)) ? steamAppId : null,
            Locale = context.Language.Apply(profile, install.InstallDir, reporter),
        }.WithProfile(chosen));
    }

    public async Task<bool> LaunchAsync(GameProfile profile, LaunchOptions options, IReporter reporter, CancellationToken cancellationToken)
    {
        using var wineScope = context.Wine.ForGame(profile.Id);
        if (await PrepareAsync(profile, options, reporter, cancellationToken).ConfigureAwait(false) is not { } prepared) return false;
        if (DownloadJobs.BlockingLaunch(profile.Id, prepared.Install.InstallDir) is { } busy)
        {
            reporter.Warn(DownloadJobs.BlockedText(busy, profile.DisplayName));
            return false;
        }
        if (!await PrefixLeftovers.ReadyAsync(profile.DisplayName, prepared.Install.InstallDir, reporter, cancellationToken).ConfigureAwait(false)) return false;
        var account = (await context.Session.GetAccountAsync(cancellationToken).ConfigureAwait(false))!;

        if (OperatingSystem.IsWindows() && prepared.Request.SteamAppId is { Length: > 0 } steamAppId
            && options.Profile is null && options.GameArgs is null && !options.FromSteam && options.Paused is null && !LaunchService.StartsThroughBattlelog(profile.Id) && context.Settings.LaunchViaSteam(profile.Id))
            return await LaunchThroughSteamAsync(profile, prepared, steamAppId, reporter, cancellationToken).ConfigureAwait(false);

        if (!options.FromSteam) await context.Tools.StartSteamAsync(prepared.Install, reporter, cancellationToken).ConfigureAwait(false);
        await context.Activation.EnsureLicenseAsync(profile, prepared.Install.InstallDir, reporter, cancellationToken).ConfigureAwait(false);
        var shared = context.SharedLsx;
        var ownLsx = shared is null ? context.OwnLsx(account, new[] { profile }, reporter, options.Verbose) : null;
        var lsx = shared ?? ownLsx!;
        var request = prepared.Request;
        if (lsx.EnsureStarted()) request = request with { LsxPort = lsx.Port };
        var stub = (options.StubEa || context.Wine.IsNeeded) && shared is null ? EaStub.Apply(reporter) : null;
        try
        {
            if (LicenseStore.RememberGameToken(profile.ContentId).Failure is { } backupProblem) reporter.Warn(backupProblem);
            if (!GameLauncher.IsAnyRunningUnder(prepared.Install.InstallDir)) await context.Cloud.BeforeLaunchAsync(profile, reporter, cancellationToken).ConfigureAwait(false);
            context.RaiseStarting(profile);
            LaunchTools.Report(options.Paused is { } paused && OperatingSystem.IsWindows()
                ? new GameLaunchResult(await StartPausedAsync(request, paused, cancellationToken).ConfigureAwait(false))
                : await new GameLauncher().LaunchAsync(request, cancellationToken).ConfigureAwait(false), reporter);
            reporter.Info($"Launched {profile.DisplayName} from {prepared.Install.InstallDir}.");
            context.RaiseStarted(profile, prepared.Install.InstallDir, LaunchService.ActivityOf(request.CommandLine));

            if (ownLsx is null) return true;
            if (!ownLsx.IsListening)
            {
                reporter.Info("(not hosting LSX; this verifies startup. Use 'join' for BF3 servers or 'serve' for Battlelog.)");
                return true;
            }
            reporter.Info("Hosting LSX while the game runs.");
            await LaunchService.WaitWhileRunningAsync(prepared.Install.InstallDir, StartupGrace, cancellationToken).ConfigureAwait(false);
            reporter.Info("Game exited; LSX server stopped.");
            await context.Cloud.AfterPlayAsync(profile, reporter, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        finally
        {
            ownLsx?.Dispose();
            stub?.Dispose();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task<IReadOnlyList<string>> StartPausedAsync(GameLaunchRequest request, Func<int, Task> paused, CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        request = await GameLauncher.WithLaunchTokenAsync(request, warnings, cancellationToken).ConfigureAwait(false);
        var (pid, resume) = SuspendedLauncher.CreateSuspended(request);
        try { await paused(pid).ConfigureAwait(false); }
        finally { resume(); }
        return warnings;
    }

    private static readonly TimeSpan SteamStartTimeout = TimeSpan.FromMinutes(3);

    private static async Task<bool> WaitForStartAsync(string dir, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (GameLauncher.IsAnyRunningUnder(dir)) return true;
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }
        return false;
    }

    private static void ClaimSteamLinks(IReporter reporter)
    {
        try
        {
            if (Link2EaScheme.ClaimUnhandled(SelfUpdate.InstalledPath))
                reporter.Info("Nothing on this PC opened Steam's links to EA games, so Snow opens them now (undo: snow stub-ea off).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            reporter.Warn($"Snow couldn't take Steam's links to EA games, so Steam may not start the game: {ex.Message}");
        }
    }

    private async Task<bool> LaunchThroughSteamAsync(GameProfile profile, PreparedLaunch prepared, string steamAppId, IReporter reporter,
        CancellationToken cancellationToken)
    {
        var dir = prepared.Install.InstallDir;
        if (!GameLauncher.IsAnyRunningUnder(dir)) await context.Cloud.BeforeLaunchAsync(profile, reporter, cancellationToken).ConfigureAwait(false);
        context.RaiseStarting(profile);
        ClaimSteamLinks(reporter);
        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"steam://rungameid/{steamAppId}") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            reporter.Warn($"{profile.DisplayName} is a Steam copy, and Steam couldn't be started: {ex.Message}");
            return false;
        }
        reporter.Info($"Handed {profile.DisplayName} to Steam (your copy is Steam's); waiting for it to start.");
        if (!await WaitForStartAsync(dir, SteamStartTimeout, cancellationToken).ConfigureAwait(false))
        {
            reporter.Warn($"{profile.DisplayName} didn't start within {SteamStartTimeout.TotalMinutes:0} minutes of handing it to Steam.");
            return false;
        }
        context.RaiseStarted(profile, dir, activity: null);
        if (context.SharedLsx is not null) return true;
        await LaunchService.WaitWhileRunningAsync(dir, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
        await context.Cloud.AfterPlayAsync(profile, reporter, CancellationToken.None).ConfigureAwait(false);
        return true;
    }
}
