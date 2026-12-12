using Snow.Content.Download;
using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed record HostOptions(bool? Battlelog = null, PresenceMode? Presence = null, bool StubEa = false, bool LsxAtStart = false, bool Verbose = false,
    Func<byte[], bool>? ShowsSomeone = null, bool Chat = false);

public sealed class SnowHost : IAsyncDisposable
{
    private readonly GameStatusFeed _status;
    private readonly SnowSession _session;
    private readonly GameResolver _resolver;
    private readonly LibraryService _library;
    private readonly FriendsHub _friends;
    private readonly LaunchServiceFactory _launches;
    private readonly DownloadThrottle _throttle;
    private readonly IWineEnvironment _wine;
    private readonly LsxAccountFactory _lsxAccounts;
    private readonly ISettingsStore _settingsStore;
    private readonly Notifications _notifications;
    private volatile SnowSettings _settings;
    private readonly HostOptions _options;
    private readonly IReporter _reporter;
    private readonly CancellationTokenSource _stop = new();

    private readonly PlayState _play = new();
    private readonly FriendRoster _roster = new();
    private readonly EaClientStubs _stubs;
    private readonly GameTracker _tracker;
    private readonly OwnServerFinder _serverFinder;
    private readonly PresenceConnection _presence;
    private readonly ChatConnection _chat;
    private readonly BattlelogLauncher _battlelog;
    private readonly HostDownloads _downloads;
    private readonly UpdateChecker _updates;
    private readonly HostCommandRunner _commands;
    private readonly AvatarCache _avatars;

    private Dictionary<string, GameProfile> _games = new(StringComparer.OrdinalIgnoreCase);
    private LsxHost? _lsx;
    private GravatarRelay? _gravatar;
    private readonly FriendGravatars _gravatars;
    private BattlelogPresenceLink? _battlelogPresence;
    private DiscordPresence? _discord;

    public SnowHost(HostServices services, HostOptions options, IReporter reporter)
    {
        var (session, resolver, library, installs, updates, friends, launches, site, throttle, tools, settingsStore, notifications, languageFiles) = services;
        _session = session;
        _resolver = resolver;
        _library = library;
        _friends = friends;
        _launches = launches;
        _throttle = throttle;
        _wine = tools.Wine;
        _lsxAccounts = tools.LsxAccounts;
        _settingsStore = settingsStore;
        _notifications = notifications;
        var settings = settingsStore.Load();
        _settings = settings;
        _options = options;
        _reporter = reporter;
        var stop = _stop.Token;
        _play.Changed += _ => PlayChanged?.Invoke();
        _status = new GameStatusFeed(_play, notifications, reporter, stop);

        _stubs = new EaClientStubs(reporter, tools.Wine);
        _tracker = new GameTracker(_play, (profile, key) => key == "vu"
            ? Task.CompletedTask
            : Launcher.Cloud.AfterPlayAsync(profile, _reporter, CancellationToken.None), stop);
        _presence = new PresenceConnection(session, _play, _roster, () => _settings, options.Presence ?? settings.Presence, notifications, reporter, stop);
        _chat = new ChatConnection(session, settingsStore, notifications, reporter, stop);
        _serverFinder = new OwnServerFinder(session, _play, () => _battlelog?.GameState, ReportServer, stop);
        _battlelog = new BattlelogLauncher(new BattlelogLaunchContext(session, site, _play, _tracker, _stubs, _serverFinder,
            () => _games, () => _lsx!, () => Launcher, tools, reporter, options.Verbose));
        _downloads = new HostDownloads(resolver, installs, updates, languageFiles, tools.Locator, notifications, reporter);
        _updates = new UpdateChecker(library, updates, _play, _downloads, settingsStore, notifications, reporter, options.Verbose, stop);
        _commands = new HostCommandRunner(resolver, () => Launcher, _play, _downloads, _updates, OnSettingsChanged, options.Verbose, reporter, _stop.Token);
        _gravatars = new FriendGravatars(new FriendLocator(session));
        _avatars = new AvatarCache(session.CreateSalAsync, showsSomeone: options.ShowsSomeone,
            gravatarFor: (pd, ct) => _gravatars.ForAsync(_roster.List?.FirstOrDefault(f => f.Pd == pd)?.DisplayName, ct));
    }

    public LaunchService Launcher { get; private set; } = null!;

    public IReadOnlyList<GameProfile> Games => _games.Values.Distinct().ToList();

    public bool BattlelogEnabled { get; private set; }

    public bool BattlelogRunning => _battlelog.Running;

    public PresenceMode Presence => _presence.Mode;

    public GameProfile? Playing => _play.Game;

    public IReadOnlyList<PlaySession> Sessions => _play.Sessions;

    public Snow.Core.Game.GameStatus? GameStatus(string gameId) => _status.Latest(gameId);

    public Snow.Core.Game.GameStatus? GameError(string gameId) => _status.LastError(gameId);

    public event Action? PlayChanged;

    public event Action<GameProfile?>? PlayingChanged
    {
        add => _play.GameChanged += value;
        remove => _play.GameChanged -= value;
    }

    public PresenceBook Friends => _roster.Presence;

    public ChatConnection Chat => _chat;

    public SnowPlay? Server => _play.Server;

    public event Action<SnowPlay?>? ServerChanged
    {
        add => _play.ServerChanged += value;
        remove => _play.ServerChanged -= value;
    }

    public DownloadJobs Downloads => _downloads.Jobs;

    public static string DescribeJob(DownloadJob j) => HostDownloads.Describe(j);

    public event Action<IReadOnlyList<UpdateNotice>>? UpdatesFound
    {
        add => _updates.UpdatesFound += value;
        remove => _updates.UpdatesFound -= value;
    }

    public bool Idle => !_tracker.Busy && _play.Sessions.Count == 0 && !_commands.Busy
        && _downloads.Jobs.Jobs.All(j => j.State is not (JobState.Running or JobState.Queued));

    public Task RestartRequested => _updates.RestartRequested;

    public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
    {
        var account = await _session.GetAccountAsync(cancellationToken).ConfigureAwait(false);
        if (account is null || await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is null)
        {
            _reporter.Warn("Not signed in. Run: snow login");
            return false;
        }

        _games = await _resolver.BuildBattlelogMapAsync(_reporter, cancellationToken).ConfigureAwait(false);
        var bridge = new LsxPresenceBridge(_play, _roster, _friends, _avatars, _wine, () => _battlelog.GameState, _reporter, _options.Verbose, _stop.Token);
        _lsx = new LsxHost(bridge.Attach(_lsxAccounts.Create(_session, account, Games, _reporter)), _reporter, _options.Verbose);
        Launcher = _launches.Create(_lsx);
        Launcher.GameStarted += (profile, dir) =>
        {
            _play.Activity = Launcher.LastActivity;
            _tracker.Track(profile, dir);
            if (_play.Activity is null) _ = _serverFinder.FindAsync(profile);
        };
        Launcher.Starting += _ => _stubs.ApplyForGamePrefix();
        Launcher.Starting += profile => _play.SetFromBattlelog(profile.Id, false);
        Launcher.ServerJoined += (_, play) => ReportServer(play);
        Launcher.VuStarted += FollowVu;
        Launcher.VuServerJoined += (id, gameAddress) => _ = _serverFinder.ReportVuServerAsync(id, gameAddress);
        Launcher.VuServerLeft += () => { if (Server is { Game: "vu" }) ReportServer(null); };
        if (_options.Verbose) Launcher.VuConsoleLine += line => _reporter.Info($"[vu] {line}");

        if (_options.StubEa || _wine.IsNeeded) _stubs.ApplyGeneral();

        BattlelogEnabled = (_options.Battlelog ?? _settings.Battlelog) && Games.Any(g => GameResolver.HasBattlelogJoin(g.Id));
        if (BattlelogEnabled) _battlelog.Start();
        if (_options.LsxAtStart) _lsx.EnsureStarted();
        if (_settings.Gravatar)
        {
            _gravatar = new GravatarRelay(_reporter, _options.Verbose);
            if (!_gravatar.Start()) { _gravatar.Dispose(); _gravatar = null; }
        }
        _presence.Start();
        await _chat.SetEnabledAsync(_options.Chat && _presence.Mode != PresenceMode.Off).ConfigureAwait(false);
        if (Games.Select(g => g.Id).FirstOrDefault(GameResolver.HasBattlelogJoin) is { } section)
        {
            _battlelogPresence = new BattlelogPresenceLink(_session, section, _reporter, _stop.Token);
            _ = _battlelogPresence.SetModeAsync(_presence.Mode);
        }
        _notifications.DesktopUnavailable += WarnNotificationsUnavailable;
        if (_settings.Notifications) _ = Task.Run(_notifications.CheckDesktop);
        _ = HostControl.ServeAsync(_commands.RunAsync, _reporter, _stop.Token);
        if (_settings.UpdateCheck) _ = _updates.CheckGamesDailyAsync();
        if (_settings.UpdateCheck) _ = _updates.CheckSnowDailyAsync();
        _discord = new DiscordPresence(_settingsStore, _reporter);
        _ = new DiscordStatusUpdater(_session, _play, () => _settings, _discord, _stop.Token).RunAsync();
        _ = new ActiveGameWatcher(_session, _play, _reporter, _options.Verbose, _stop.Token).RunAsync();
        _ = AdoptRunningGameAsync(_stop.Token);
        ApplyDownloadLimit();
        PlayingChanged += _ => ApplyDownloadLimit();
        if (File.Exists(DownloadJobs.FilePath)) _ = Downloads;
        return true;
    }

    public async Task SetPresenceAsync(PresenceMode mode)
    {
        await _presence.SetModeAsync(mode).ConfigureAwait(false);
        await _chat.SetEnabledAsync(_options.Chat && mode != PresenceMode.Off).ConfigureAwait(false);
        if (_battlelogPresence is { } battlelog) await battlelog.SetModeAsync(mode).ConfigureAwait(false);
    }

    public void ReportServer(SnowPlay? play)
    {
        if (_play.ReportServer(play) && play is not null) _reporter.Info($"On server: {play.ServerName ?? play.Server}");
    }

    private void OnSettingsChanged()
    {
        _settings = _settingsStore.Load();
        Snow.Core.Platform.Wine.Reload();
        ApplyDownloadLimit();
    }

    private void ApplyDownloadLimit()
    {
        var limit = _settings.DownloadLimitFor(Playing is not null);
        if (limit == _throttle.BytesPerSecond) return;
        _throttle.BytesPerSecond = limit;
        if (Downloads.Jobs.Count > 0) _reporter.Info($"Download speed: {DownloadLimit.Describe(limit)}.");
    }

    private static readonly TimeSpan AdoptEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan InstalledListFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan InstalledRetryAfter = TimeSpan.FromMinutes(1);

    private async Task AdoptRunningGameAsync(CancellationToken stop)
    {
        IReadOnlyList<GameInstall> installed = [];
        var listAgainAt = DateTime.MinValue;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (DateTime.UtcNow >= listAgainAt)
                {
                    try
                    {
                        installed = await _library.InstalledGamesAsync(stop).ConfigureAwait(false);
                        listAgainAt = DateTime.UtcNow + InstalledListFor;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
                    {
                        listAgainAt = DateTime.UtcNow + InstalledRetryAfter;
                    }
                }
                var running = GameProcesses.RunningImagePaths().ToList();
                var vu = VeniceUnleashed.IsRunning;
                if (vu && !_play.Sessions.Any(r => r.Game.Id == "vu") && installed.FirstOrDefault(g => g.Profile.Id == KnownGames.Bf3.Alias) is { } bf3)
                {
                    _reporter.Info("Venice Unleashed is running; following it.");
                    FollowVu(VuLauncher.ProfileFor(bf3.Profile), foundRunning: true);
                }
                foreach (var game in installed)
                {
                    if (vu && game.Profile.Id == KnownGames.Bf3.Alias) continue;
                    if (_play.Sessions.Any(r => r.Game.Id == game.Profile.Id) || _tracker.IsTracking(game.InstallDir) || BeingWorkedOn(game)
                        || !IsRunningUnder(running, game.InstallDir)) continue;
                    Adopt(game);
                }
                await Task.Delay(AdoptEvery, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    private bool BeingWorkedOn(GameInstall game) =>
        Downloads.Jobs.Any(j => j.State == JobState.Running && string.Equals(j.Game, game.Profile.Id, StringComparison.OrdinalIgnoreCase));

    private static bool IsRunningUnder(IEnumerable<string> runningImages, string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return false;
        return runningImages.Any(path => GameLauncher.IsGameImage(path, installDir));
    }

    private void FollowVu(GameProfile vu) => FollowVu(vu, foundRunning: false);

    private void FollowVu(GameProfile vu, bool foundRunning)
    {
        _tracker.Track(vu, "vu", () => VeniceUnleashed.IsRunning, foundRunning);
        _ = _serverFinder.FollowVuAsync();
    }

    private void Adopt(GameInstall game)
    {
        var process = GameProcesses.Find(game.Profile.ProcessName).FirstOrDefault();
        var commandLine = process is null ? null : GameProcesses.CommandLine(process);
        var activity = _play.Activity = LaunchService.ActivityOf(commandLine);
        _reporter.Info($"{game.Profile.DisplayName} is running{(activity is { } a ? $" ({a.ToLowerInvariant()})" : "")}; following it.");
        if (!string.IsNullOrEmpty(game.Profile.BattlelogTag) && !string.IsNullOrEmpty(game.Profile.PipeName))
            _battlelog.GameState?.StartTracking(game.Profile.PipeName, game.Profile.ProcessName, game.Profile.BattlelogTag, multiplayer: activity is null,
                relay: StatePipeRelay.For(game.Profile.Id, _reporter));
        _tracker.Track(game.Profile, game.InstallDir, foundRunning: true);
        if (activity is null) _ = _serverFinder.FindAsync(game.Profile, alreadyRunning: true);
    }

    private void WarnNotificationsUnavailable(string problem) => _reporter.Warn(problem);

    public bool SetGravatarRelay(bool on)
    {
        if (!on)
        {
            _gravatar?.Dispose();
            _gravatar = null;
            return false;
        }
        if (_gravatar is not null) return true;
        var relay = new GravatarRelay(_reporter, _options.Verbose);
        if (!relay.Start()) { relay.Dispose(); return false; }
        _gravatar = relay;
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _notifications.DesktopUnavailable -= WarnNotificationsUnavailable;
        var battlelogWasRunning = _battlelog.Stop();
        _gravatar?.Dispose();
        _downloads.Dispose();
        _lsx?.Dispose();
        _discord?.Dispose();
        await _presence.StopAsync().ConfigureAwait(false);
        await _chat.SetEnabledAsync(false).ConfigureAwait(false);
        if (_battlelogPresence is { } battlelog) await battlelog.DisposeAsync().ConfigureAwait(false);
        _stubs.Dispose();
        if (battlelogWasRunning) _reporter.Info("Battlelog server stopped.");
        _stop.Dispose();
    }
}
