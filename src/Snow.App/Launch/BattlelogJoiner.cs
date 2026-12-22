using Snow.Activation;
using Snow.Content.Social.Presence;
using Snow.Core.Battlelog;
using Snow.Core.Game;

namespace Snow.App;

internal sealed class BattlelogJoiner(LaunchContext context, ServerBrowser? servers = null)
{
    private static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(8);

    public async Task<bool> JoinAsync(GameProfile profile, string guid, string? password, string role, bool viaEaApp, bool verbose,
        IReporter reporter, string? friendPersonaId, CancellationToken cancellationToken)
    {
        using var wineScope = context.Wine.ForGame(profile.Id);
        var token = await context.Session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        var account = await context.Session.GetAccountAsync(cancellationToken).ConfigureAwait(false);
        var session = await context.Session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false);
        if (token is null || session is null || account is null) { reporter.Warn(NotSignedInException.Hint); return false; }

        var section = profile.Id.ToLowerInvariant();
        var usesLsx = section != "bf3";

        var shared = context.SharedLsx;
        EaLocalClient? ea = null;
        LsxHost? ownLsx = null;
        IDisposable? stub = null;
        var install = context.Locator.Locate(profile, null);
        Func<string, CancellationToken, Task> launch;
        var wasRunning = false;
        try
        {
            if (viaEaApp)
            {
                ea = new EaLocalClient();
                var masterTitleId = profile.MasterTitleId;
                launch = async (cmd, ct) =>
                {
                    var offer = await ea.GetInstalledBaseGameOfferAsync(masterTitleId, ct).ConfigureAwait(false);
                    await ea.LaunchAsync(offer, cmd, ct).ConfigureAwait(false);
                };
            }
            else
            {
                if (install is null)
                {
                    reporter.Warn($"{profile.DisplayName} install not found. (Use --via-ea-app to launch through the EA app instead.)");
                    return false;
                }
                if (UnfinishedUpdate.Refuse(install, reporter) || OtherGameOpen.Refuse(install, reporter)) return false;
                context.Tools.WarnIfSetUpElsewhere(install, reporter);
                wasRunning = GameLauncher.IsRunning(install.ExecutablePath);
                if (!wasRunning && !await PrefixLeftovers.ReadyAsync(profile.DisplayName, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false)) return false;
                if (!wasRunning) await context.Activation.EnsureLicenseAsync(profile, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false);

                int? lsxPort = null;
                if (usesLsx)
                {
                    ownLsx = shared is null ? context.OwnLsx(account, new[] { profile }, reporter, verbose) : null;
                    if ((shared ?? ownLsx!).EnsureStarted()) lsxPort = (shared ?? ownLsx!).Port;
                    if (shared is null) stub = EaStub.Apply(reporter);
                }

                var launcher = new GameLauncher();
                if (LicenseStore.RememberGameToken(profile.ContentId).Failure is { } backupProblem) reporter.Warn(backupProblem);
                var locale = context.Language.Apply(profile, install.InstallDir, reporter);
                var joinProfile = context.ProfileOrNull(profile.Id, null, reporter);
                launch = async (cmd, ct) =>
                {
                    var launched = await launcher.LaunchAsync(new GameLaunchRequest
                    {
                        ExecutablePath = install.ExecutablePath,
                        CommandLine = cmd,
                        AccessToken = token,
                        PlayerName = session.PersonaName ?? "",
                        ContentId = profile.ContentId,
                        OfferId = profile.OfferId,
                        LsxPort = lsxPort,
                        ShowInSteamAs = context.Tools.ShowInSteamAs(install),
                        Locale = locale,
                    }.WithProfile(joinProfile), ct).ConfigureAwait(false);
                    LaunchTools.Report(launched, reporter);
                };
            }

            if (!viaEaApp && install is not null && !wasRunning) await context.Cloud.BeforeLaunchAsync(profile, reporter, cancellationToken).ConfigureAwait(false);
            if (!viaEaApp && install is not null && !wasRunning) await context.Tools.StartSteamAsync(install, reporter, cancellationToken).ConfigureAwait(false);
            if (!viaEaApp) context.RaiseStarting(profile);
            var joinReporter = reporter as IJoinReporter;
            joinReporter?.Join(new JoinUpdate(JoinStage.Reserving, null, null) { Game = section, ServerGuid = guid });
            var queue = new Progress<string>(message =>
            {
                reporter.Info(message);
                var numbers = NumbersIn(message);
                joinReporter?.Join(new JoinUpdate(JoinStage.Queued, null, message, numbers.Count > 0 ? numbers[0] : null)
                    { QueueTotal = numbers.Count > 1 ? numbers[1] : null });
            });
            var outcome = await new JoinService(session, section).JoinAsync(guid, password, role, launch, cancellationToken,
                friendPersonaId, gameRunning: wasRunning, progress: queue,
                findElsewhere: ct => FindInEasListAsync(section, guid, reporter, ct)).ConfigureAwait(false);
            var where = outcome.ServerName is null ? "" : $" [{outcome.ServerName}]";
            joinReporter?.Join(outcome.Status == JoinStatus.Launched
                ? new JoinUpdate(wasRunning ? JoinStage.Switching : JoinStage.Launching, outcome.ServerName, profile.DisplayName) { Game = section, ServerGuid = guid }
                : new JoinUpdate(JoinStage.Failed, outcome.ServerName, outcome.Message));
            reporter.Info((outcome.Status == JoinStatus.Launched
                ? (wasRunning ? $"Switching {profile.DisplayName} to the server." : $"Launching {profile.DisplayName}.")
                : outcome.Message) + where);
            if (outcome.Status == JoinStatus.Launched && install is not null)
            {
                context.RaiseStarted(profile, install.InstallDir, activity: null);
                context.RaiseServerJoined(profile, new SnowPlay(section, guid, outcome.ServerName, session.PersonaId));
                ServerBookmarks.AddRecent(section, guid, outcome.ServerName);
            }

            if (ownLsx?.IsListening == true && install is not null && outcome.Status == JoinStatus.Launched)
            {
                reporter.Info("Hosting LSX while the game runs.");
                await LaunchService.WaitWhileRunningAsync(install.InstallDir, StartupGrace, cancellationToken).ConfigureAwait(false);
                await context.Cloud.AfterPlayAsync(profile, reporter, CancellationToken.None).ConfigureAwait(false);
            }
            return outcome.Status is JoinStatus.Launched or JoinStatus.Queued;
        }
        finally
        {
            ea?.Dispose();
            ownLsx?.Dispose();
            stub?.Dispose();
        }
    }

    private async Task<JoinTarget?> FindInEasListAsync(string game, string guid, IReporter reporter, CancellationToken cancellationToken)
    {
        if (servers is null || await servers.FindJoinTargetAsync(game, guid, cancellationToken).ConfigureAwait(false) is not { } target) return null;
        reporter.Info($"Battlelog has no page for this server; joining with the game id from EA's server list ({target.GameId}).");
        return target;
    }

    private static List<int> NumbersIn(string message) =>
        System.Text.RegularExpressions.Regex.Matches(message, @"\d+").Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();

    public async Task<bool> PlaySoloAsync(GameProfile profile, string? coopMission, string difficulty, string? launchProfile, IReporter reporter, CancellationToken cancellationToken)
    {
        using var wineScope = context.Wine.ForGame(profile.Id);
        var section = profile.Id.ToLowerInvariant();
        var name = profile.DisplayName;
        var install = context.Locator.Locate(profile, null);
        if (install is null) { reporter.Warn($"{name} isn't installed. Run: snow download {section}"); return false; }
        if (UnfinishedUpdate.Refuse(install, reporter) || OtherGameOpen.Refuse(install, reporter)) return false;
        if (GameLauncher.IsRunning(install.ExecutablePath)) { reporter.Warn($"{name} is already running. Close it first."); return false; }
        if (!await PrefixLeftovers.ReadyAsync(name, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false)) return false;
        if (coopMission is not null && section != "bf3") { reporter.Warn("Only Battlefield 3 has co-op."); return false; }
        await context.Activation.EnsureLicenseAsync(profile, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false);
        await context.Tools.StartSteamAsync(install, reporter, cancellationToken).ConfigureAwait(false);
        var (token, noConnection) = await context.Session.GetLaunchTokenAsync(cancellationToken).ConfigureAwait(false);
        var account = await context.Session.GetAccountAsync(cancellationToken).ConfigureAwait(false);
        if (token is null || account is null) { reporter.Warn(NotSignedInException.Hint); return false; }
        var playerName = account.DisplayName ?? "";
        var offline = coopMission is null && (noConnection || context.Settings.Presence == PresenceMode.Off);
        if (coopMission is not null && noConnection) { reporter.Warn("Co-op needs Battlelog, which can't be reached."); return false; }
        string? cmd = null;
        string? coopActivity = null;
        if (!offline)
        {
            try
            {
                if (await context.Session.Battlelog.GetAsync(cancellationToken).ConfigureAwait(false) is not { } session) { reporter.Warn(NotSignedInException.Hint); return false; }
                playerName = session.PersonaName ?? playerName;
                var battlelog = new JoinService(session, section);
                if (coopMission is null)
                {
                    reporter.Info("Starting the campaign ...");
                    cmd = await battlelog.CampaignCommandAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    reporter.Info("Starting co-op matchmaking ...");
                    (cmd, var mission, var level) = await battlelog.CoopCommandAsync(coopMission, difficulty, cancellationToken).ConfigureAwait(false);
                    var missionName = JoinService.CoopMissions.FirstOrDefault(m => m.Id == mission).Name;
                    reporter.Info($"Co-op: {missionName ?? mission}, {level.ToLowerInvariant()}.");
                    coopActivity = $"Co-op: {missionName ?? mission} ({level.ToLowerInvariant()})";
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                if (coopMission is not null) { reporter.Warn($"Co-op needs Battlelog, which can't be reached ({ex.Message})."); return false; }
                reporter.Info($"Battlelog can't be reached ({ex.Message}).");
                offline = true;
            }
            catch (InvalidOperationException ex) { reporter.Warn(ex.Message); return false; }
        }
        if (offline)
        {
            reporter.Info("Starting the campaign offline ...");
            cmd = OfflineCommandLine(install.LaunchParameters);
        }
        var activity = coopMission is not null ? coopActivity ?? "Co-op" : offline ? "Campaign (offline)" : "Campaign";

        var shared = context.SharedLsx;
        LsxHost? ownLsx = null;
        IDisposable? stub = null;
        try
        {
            int? lsxPort = null;
            if (section != "bf3")
            {
                ownLsx = shared is null ? context.OwnLsx(account, new[] { profile }, reporter, verbose: false) : null;
                if ((shared ?? ownLsx!).EnsureStarted()) lsxPort = (shared ?? ownLsx!).Port;
                if (shared is null) stub = EaStub.Apply(reporter);
                if (LicenseStore.RememberGameToken(profile.ContentId).Failure is { } backupProblem) reporter.Warn(backupProblem);
            }
            if (!GameLauncher.IsAnyRunningUnder(install.InstallDir)) await context.Cloud.BeforeLaunchAsync(profile, reporter, cancellationToken).ConfigureAwait(false);
            context.RaiseStarting(profile);
            var launched = await new GameLauncher().LaunchAsync(new GameLaunchRequest
            {
                ExecutablePath = install.ExecutablePath,
                CommandLine = cmd!,
                AccessToken = token,
                PlayerName = playerName,
                ContentId = profile.ContentId,
                OfferId = profile.OfferId,
                LsxPort = lsxPort,
                ShowInSteamAs = context.Tools.ShowInSteamAs(install),
                Locale = context.Language.Apply(profile, install.InstallDir, reporter),
            }.WithProfile(context.ProfileOrNull(profile.Id, launchProfile, reporter)), cancellationToken).ConfigureAwait(false);
            LaunchTools.Report(launched, reporter);
            reporter.Info($"Launched {name}: {activity}.");
            context.RaiseStarted(profile, install.InstallDir, activity);
            if (ownLsx?.IsListening == true)
            {
                reporter.Info("Hosting LSX while the game runs.");
                await LaunchService.WaitWhileRunningAsync(install.InstallDir, StartupGrace, cancellationToken).ConfigureAwait(false);
                await context.Cloud.AfterPlayAsync(profile, reporter, CancellationToken.None).ConfigureAwait(false);
            }
            return true;
        }
        finally
        {
            ownLsx?.Dispose();
            stub?.Dispose();
        }
    }

    public static string OfflineCommandLine(string? launchParameters) => $"{launchParameters} -webMode SPOFFLINE".Trim();
}
