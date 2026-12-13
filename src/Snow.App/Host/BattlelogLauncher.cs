using System.Text.RegularExpressions;
using Snow.Activation;
using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.Core.Platform;
using Snow.LocalServer.Battlelog;

namespace Snow.App;

internal sealed record BattlelogLaunchContext(
    SnowSession Session,
    SiteApi Site,
    PlayState Play,
    GameTracker Tracker,
    EaClientStubs Stubs,
    OwnServerFinder ServerFinder,
    Func<IReadOnlyDictionary<string, GameProfile>> Games,
    Func<LsxHost> Lsx,
    Func<LaunchService> Launcher,
    LaunchTools Tools,
    IReporter Reporter,
    bool Verbose);

internal sealed class BattlelogLauncher(BattlelogLaunchContext context)
{
    private BattlelogServer? _server;
    private readonly BattlelogOffers _offers = new(context.Session, context.Games, context.Tools);

    private readonly object _launchGate = new();
    private string? _lastLaunchCmd;
    private bool _starting;
    private DateTime _lastLaunchAt = DateTime.MinValue;

    public BattlelogGameState? GameState { get; private set; }

    public bool Running => _server is not null;

    private IReadOnlyDictionary<string, GameProfile> Games => context.Games();

    public void Start()
    {
        GameState = new BattlelogGameState(context.Verbose);
        var server = new BattlelogServer(
            LaunchAsync,
            GameState.Build,
            onKillGame: KillGame,
            isPlaying: mt => Games.Values.FirstOrDefault(x => x.MasterTitleId == mt) is { } p && GameProcesses.IsRunning(p.ProcessName),
            offers: _offers.ForAsync,
            verbose: context.Verbose);
        server.SiteApi = context.Site.HandleAsync;
        server.IsSiteOrigin = context.Site.AllowsOrigin;
        try
        {
            server.Start();
            _server = server;
            var names = Games.Values.Where(p => GameResolver.HasBattlelogJoin(p.Id)).Select(p => p.DisplayName).Distinct().OrderBy(n => n);
            context.Reporter.Info($"Battlelog games found: {string.Join(", ", names)}");
            context.Reporter.Info("Snow Battlelog server running on 127.0.0.1:3215 and :4219 (EA-app-free).");
        }
        catch (Exception ex)
        {
            context.Reporter.Warn($"Could not bind 3215/4219 - is the EA app (or another client) already running? {ex.Message}");
            GameState.Stop();
            GameState = null;
        }
    }

    public bool Stop()
    {
        var wasRunning = _server is not null;
        _server?.Stop();
        GameState?.Stop();
        return wasRunning;
    }

    private bool KillGame()
    {
        var any = false;
        foreach (var process in Games.Values.Select(p => p.ProcessName).Distinct())
        {
            if (!GameProcesses.IsRunning(process)) continue;
            foreach (var p in GameProcesses.Find(process))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or AggregateException) { }
                finally { p.Dispose(); }
            }
            any = true;
        }
        lock (_launchGate)
        {
            _lastLaunchAt = DateTime.MinValue;
            _lastLaunchCmd = null;
        }
        return any;
    }

    private async Task<bool> LaunchAsync(string offerId, string cmdParams)
    {
        cmdParams = Snow.Core.Battlelog.JoinService.ShortenCoopCommand(cmdParams);
        var reporter = context.Reporter;
        if (context.Verbose) reporter.Warn($"[serve] launch POST offer={offerId} cmd={RedactCmd(cmdParams)}");
        if (string.IsNullOrWhiteSpace(offerId) || !Games.TryGetValue(GameResolver.NormalizeOffer(offerId), out var profile))
        {
            reporter.Warn($"Battlelog posted an offer we can't place: {offerId}. Not launching.");
            return false;
        }
        using var wineScope = context.Tools.Wine.ForGame(profile.Id);
        context.Stubs.ApplyForGamePrefix();
        var install = context.Tools.Locator.Locate(profile, null);
        if (install is null)
        {
            reporter.Warn($"{profile.DisplayName} install not found; cannot launch.");
            return false;
        }
        if (UnfinishedUpdate.Refuse(install, reporter) || OtherGameOpen.Refuse(install, reporter)) return false;
        context.Tools.WarnIfSetUpElsewhere(install, reporter);
        if (DownloadJobs.BlockingLaunch(profile.Id, install.InstallDir) is { } busy)
        {
            reporter.Warn(DownloadJobs.BlockedText(busy, profile.DisplayName));
            return false;
        }

        bool skip;
        lock (_launchGate)
        {
            var sameServer = cmdParams == _lastLaunchCmd;
            var justLaunched = DateTime.UtcNow - _lastLaunchAt < TimeSpan.FromSeconds(8);
            skip = _starting || justLaunched || (sameServer && GameProcesses.IsRunning(profile.ProcessName));
            if (!skip)
            {
                _starting = true;
                _lastLaunchCmd = cmdParams;
                _lastLaunchAt = DateTime.UtcNow;
            }
        }
        if (skip)
        {
            GameState!.StartTracking(profile.PipeName, profile.ProcessName, profile.BattlelogTag, multiplayer: LaunchService.ActivityOf(cmdParams) is null,
                relay: StatePipeRelay.For(profile.Id, reporter));
            reporter.Info($"{profile.DisplayName} already launching/running; not relaunching.");
            return true;
        }
        try { return await StartAsync(profile, install, cmdParams).ConfigureAwait(false); }
        finally
        {
            lock (_launchGate)
            {
                _starting = false;
                if (_lastLaunchCmd is not null) _lastLaunchAt = DateTime.UtcNow;
            }
        }
    }

    private async Task<bool> StartAsync(GameProfile profile, GameInstall install, string cmdParams)
    {
        var reporter = context.Reporter;
        if (!await PrefixLeftovers.ReadyAsync(profile.DisplayName, install.InstallDir, reporter, CancellationToken.None).ConfigureAwait(false)) return false;
        if (!GameLauncher.IsAnyRunningUnder(install.InstallDir)) await context.Tools.StartSteamAsync(install, reporter, CancellationToken.None).ConfigureAwait(false);
        var token = await context.Session.GetAccessTokenAsync().ConfigureAwait(false);
        var account = await context.Session.GetAccountAsync().ConfigureAwait(false);
        if (token is null || account is null) { reporter.Warn("Access token unavailable; sign in again."); return false; }

        var lsx = context.Lsx();
        int? lsxPort = lsx.EnsureStarted() ? lsx.Port : null;
        if (LicenseStore.RememberGameToken(profile.ContentId).Failure is { } backupProblem) reporter.Warn(backupProblem);
        if (!GameLauncher.IsAnyRunningUnder(install.InstallDir))
        {
            await new ActivationService(context.Session).EnsureLicenseAsync(profile, install.InstallDir, reporter).ConfigureAwait(false);
            await context.Launcher().Cloud.BeforeLaunchAsync(profile, reporter).ConfigureAwait(false);
        }
        context.Play.SetFromBattlelog(profile.Id, true);
        var launched = await new GameLauncher().LaunchAsync(new GameLaunchRequest
        {
            ExecutablePath = install.ExecutablePath,
            CommandLine = cmdParams,
            AccessToken = token,
            PlayerName = account.DisplayName ?? "player",
            ContentId = profile.ContentId,
            OfferId = profile.OfferId,
            LsxPort = lsxPort,
            ShowInSteamAs = context.Tools.ShowInSteamAs(install),
            Locale = context.Tools.Language.Apply(profile, install.InstallDir, reporter),
        }.WithProfile(context.Tools.Profiles.Pick(profile.Id, null, out _)), CancellationToken.None).ConfigureAwait(false);
        LaunchTools.Report(launched, reporter);
        context.Play.Activity = LaunchService.ActivityOf(cmdParams);
        GameState!.StartTracking(profile.PipeName, profile.ProcessName, profile.BattlelogTag, multiplayer: context.Play.Activity is null,
            relay: StatePipeRelay.For(profile.Id, reporter));
        reporter.Info($"Battlelog launched {profile.DisplayName}.");
        context.Tracker.Track(profile, install.InstallDir);
        _ = context.ServerFinder.FindAsync(profile);
        return true;
    }

    internal static string RedactCmd(string cmd)
    {
        if (string.IsNullOrEmpty(cmd)) return cmd ?? "";
        var s = Regex.Replace(cmd, @"(?i)(-{0,2}\S*(?:token|auth|code|sign|secret|password|ticket)\S*[=\s"":]+)(\S+)", "$1<redacted>");
        return Regex.Replace(s, @"(?<=[=\s"":/])[A-Za-z0-9+/_\-\.]{48,}", "<redacted>");
    }
}
