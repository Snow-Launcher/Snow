using Avalonia.Threading;
using Snow.App;
using Snow.Content.Social.Presence;
using Snow.Core.Game;

namespace Snow.Gui.Services;

public sealed record AppNotification(NotificationKind Kind, string Title, string Body, DateTime At, string? Subject = null);

public sealed class AppHost : IAsyncDisposable
{
    private readonly SnowHostFactory _factory;
    private readonly GuiReporter _reporter;
    private readonly GameOwners _owners;
    private readonly List<AppNotification> _notifications = new();

    private readonly InstallQuestion _installQuestion;

    private readonly EaStubQuestion _eaStub;

    public AppHost(SnowHostFactory factory, GuiReporter reporter, Notifications notifications, GameOwners owners, InstallQuestion installQuestion, EaStubQuestion eaStub)
    {
        _eaStub = eaStub;
        _installQuestion = installQuestion;
        _factory = factory;
        _reporter = reporter;
        _owners = owners;
        notifications.Shown += (kind, title, body, subject) => Dispatcher.UIThread.Post(() =>
        {
            var note = new AppNotification(kind, title, body, DateTime.Now, subject);
            if (kind != NotificationKind.Messages) _notifications.Insert(0, note);
            NotificationAdded?.Invoke(note);
        });
    }

    public SnowHost? Host { get; private set; }

    public bool External { get; private set; }

    public string? Problem { get; private set; }

    public IReadOnlyList<AppNotification> Notifications => _notifications;

    public event Action? Changed;

    public event Action<Snow.App.DownloadJob>? DownloadChanged;

    public event Action<Snow.App.DownloadJob>? DownloadRemoved;

    public event Action<AppNotification>? NotificationAdded;

    public event Action<string>? ChatChanged;

    public event Action? SnowUpdated;

    public event Action<IReadOnlyList<UpdateNotice>>? UpdatesFound;

    public IReadOnlyList<Snow.App.DownloadJob> Jobs => Host?.Downloads.Jobs ?? Array.Empty<Snow.App.DownloadJob>();

    private readonly SemaphoreSlim _starting = new(1, 1);

    public async Task StartAsync()
    {
        await _starting.WaitAsync();
        try { await StartOnceAsync(); }
        finally { _starting.Release(); }
    }

    private async Task StartOnceAsync()
    {
        if (Host is not null) return;
        if (await HostControl.IsRunningAsync())
        {
            External = true;
            _reporter.Background.Info("Snow is already running (snow serve): games start there.");
            Changed?.Invoke();
            return;
        }
        var host = _factory.Create(new HostOptions(ShowsSomeone: AvatarStore.NotFlat, Chat: true), _reporter.Background);
        bool started;
        try { started = await host.StartAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException
                                       or System.Text.Json.JsonException or System.Net.HttpListenerException or System.Net.Sockets.SocketException)
        {
            await host.DisposeAsync();
            Problem = $"Snow's host didn't start: {ex.Message}";
            _reporter.Warn(Problem);
            Changed?.Invoke();
            return;
        }
        if (!started)
        {
            await host.DisposeAsync();
            Problem = "Not signed in.";
            Changed?.Invoke();
            return;
        }
        Problem = null;
        Host = host;
        host.PlayingChanged += _ => From(host, () => Changed?.Invoke());
        host.ServerChanged += _ => From(host, () => Changed?.Invoke());
        host.PlayChanged += () => From(host, () => Changed?.Invoke());
        host.UpdatesFound += found => From(host, () => UpdatesFound?.Invoke(found));
        host.Friends.Changed += _ => From(host, () => Changed?.Invoke());
        host.Chat.Book.Changed += pd => From(host, () => ChatChanged?.Invoke(pd));
        host.Chat.ConnectedChanged += () => From(host, () => Changed?.Invoke());
        host.Downloads.Changed += job => From(host, () => DownloadChanged?.Invoke(job));
        host.Downloads.Removed += job => From(host, () => DownloadRemoved?.Invoke(job));
        _ = host.RestartRequested.ContinueWith(_ => From(host, () => SnowUpdated?.Invoke()), TaskScheduler.Default);
        Changed?.Invoke();
    }

    private async Task<bool> RunInHostAsync(HostCommand command, IReporter say, CancellationToken cancellationToken)
    {
        switch (await HostControl.TryRunAsync(command, say, cancellationToken))
        {
            case 0: return true;
            case null:
                say.Warn(Problem is { } problem ? $"Snow can't join right now: {problem}" : "Snow's host isn't running, so it can't join. Restart the app.");
                return false;
            default: return false;
        }
    }

    public async Task RestartAsync()
    {
        await _starting.WaitAsync();
        try
        {
            if (External) return;
            if (Host is { } old)
            {
                Host = null;
                Changed?.Invoke();
                await old.DisposeAsync();
            }
            Problem = null;
            await StartOnceAsync();
        }
        finally { _starting.Release(); }
    }

    private void From(SnowHost host, Action raise) => Dispatcher.UIThread.Post(() =>
    {
        if (ReferenceEquals(Host, host)) raise();
    });

    public bool Idle => Host?.Idle ?? true;

    public GameProfile? Playing => Host?.Playing;

    public IReadOnlyList<PlaySession> Sessions => Host?.Sessions ?? [];

    public Snow.Core.Game.GameStatus? GameStatus(string gameId) => Host?.GameStatus(gameId);

    public Snow.Core.Game.GameStatus? GameError(string gameId) => Host?.GameError(gameId);

    public async Task<bool> LaunchAsync(GameProfile profile, string? launchProfile)
    {
        if (LaunchService.StartsThroughBattlelog(profile.Id)) return await PlayCampaignAsync(profile, launchProfile);
        if (!await _eaStub.ReadyAsync(profile.Id, profile.DisplayName)) return false;
        using var hold = _owners.HoldWhileStarting();
        if (!await _owners.EnsureAsync(profile)) return false;
        if (Host is { } host) return await host.Launcher.LaunchAsync(profile, new LaunchOptions(Profile: launchProfile), _reporter.Background);
        return await HostControl.TryRunAsync(new HostCommand("launch", Game: profile.Id, Profile: launchProfile), _reporter.Background) == 0;
    }

    public async Task<bool> PlayCampaignAsync(GameProfile profile, string? launchProfile = null)
    {
        if (!await _eaStub.ReadyAsync(profile.Id, profile.DisplayName)) return false;
        using var hold = _owners.HoldWhileStarting();
        if (!await _owners.EnsureAsync(profile)) return false;
        if (Host is { } host) return await host.Launcher.PlaySoloAsync(profile, null, "NORMAL", launchProfile, _reporter.Background);
        return await HostControl.TryRunAsync(new HostCommand("solo", Game: profile.Id, Profile: launchProfile), _reporter.Background) == 0;
    }

    public async Task<bool> PlayCoopAsync(GameProfile bf3, string mission, string difficulty, IReporter? reporter = null)
    {
        var say = reporter ?? _reporter.Background;
        using var hold = _owners.HoldWhileStarting();
        if (!await _owners.EnsureAsync(bf3)) return false;
        if (Host is { } host) return await host.Launcher.PlaySoloAsync(bf3, mission, difficulty, null, say);
        return await HostControl.TryRunAsync(new HostCommand("solo", Game: bf3.Id, CoopMission: mission, Difficulty: difficulty), say) == 0;
    }

    public async Task<bool> LaunchVuAsync()
    {
        using var hold = _owners.HoldWhileStarting();
        if (!await _owners.EnsureAsync(null, "vu")) return false;
        if (Host is { } host) return await host.Launcher.LaunchVuAsync(new VuLaunchOptions(), _reporter.Background);
        return await HostControl.TryRunAsync(new HostCommand("launch-vu"), _reporter.Background) == 0;
    }

    public Task<bool> InstallVuAsync() =>
        Host is { } host ? host.Launcher.InstallVuAsync(_reporter) : Task.FromResult(false);

    public async Task<bool> JoinAsync(GameProfile? profile, string game, string server, string? friendPersonaId = null, bool spectate = false,
        IReporter? reporter = null, string? password = null, CancellationToken cancellationToken = default)
    {
        var say = reporter ?? _reporter.Background;
        if (!await _eaStub.ReadyAsync(game, profile?.DisplayName ?? game)) return false;
        using var hold = _owners.HoldWhileStarting();
        if (!await _owners.EnsureAsync(profile, game)) return false;
        if (Host is null && !External) await StartAsync();
        if (game == "vu")
        {
            if (Host is { } vuHost) return await vuHost.Launcher.JoinVuAsync(server, password, spectate, say, cancellationToken);
            return await RunInHostAsync(new HostCommand("join-vu", Server: server, Password: password, Spectate: spectate), say, cancellationToken);
        }
        var role = spectate ? "spectator" : "soldier";
        if (Host is { } host && profile is not null)
            return await host.Launcher.JoinAsync(profile, server, password, role, viaEaApp: false, verbose: false, say, friendPersonaId, cancellationToken);
        return await RunInHostAsync(new HostCommand("join", Game: profile?.Id ?? game, Server: server, Password: password, Role: role, FriendPersonaId: friendPersonaId),
            say, cancellationToken);
    }

    public string? CurrentServer => Host?.Server?.ServerName;

    public async Task<bool> QueueForAsync(GameProfile? profile, Snow.App.DownloadJob job)
    {
        if (!await _owners.EnsureAsync(profile, job.Game)) return false;
        if (job.Kind == JobKind.Install && profile is not null)
        {
            if (await _installQuestion.AskAsync(profile, job) is not { } chosen) return true;
            job = chosen;
        }
        return Queue(job);
    }

    public bool Queue(Snow.App.DownloadJob job)
    {
        if (Host is not { } host) return false;
        var queued = host.Downloads.Enqueue(job);
        _reporter.Info(queued.Id == job.Id
            ? $"{job.Label}: {job.Kind.ToString().ToLowerInvariant()} queued."
            : $"{queued.Label} is already in Downloads.");
        return true;
    }

    public static Task SettingsChangedAsync() => HostControl.TryRunAsync(new HostCommand("settings-changed"), NullReporter.Instance);

    public IReadOnlyDictionary<string, FriendPresence> Presence =>
        Host?.Friends.All ?? new Dictionary<string, FriendPresence>();

    public async ValueTask DisposeAsync()
    {
        if (Host is { } host) await host.DisposeAsync();
    }
}
