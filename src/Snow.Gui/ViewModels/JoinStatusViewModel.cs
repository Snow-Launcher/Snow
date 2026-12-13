using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Snow.App;
using Snow.Core.Battlelog;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public enum StepState { Pending, Current, Done, Failed }

public sealed class JoinStep(string title) : ObservableObject
{
    private string _title = title;
    private StepState _state;
    private string? _detail;

    public string Title { get => _title; set => Set(ref _title, value); }
    public string? Detail { get => _detail; set { if (Set(ref _detail, value)) OnPropertyChanged(nameof(HasDetail)); } }
    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public StepState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            foreach (var n in new[] { nameof(IsPending), nameof(IsCurrent), nameof(IsDone), nameof(IsFailed) }) OnPropertyChanged(n);
        }
    }

    public bool IsPending => State == StepState.Pending;
    public bool IsCurrent => State == StepState.Current;
    public bool IsDone => State == StepState.Done;
    public bool IsFailed => State == StepState.Failed;
}

public sealed class JoinStatusViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan LoadingFor = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DoneShown = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan RestartWithin = TimeSpan.FromSeconds(90);

    private readonly AppHost _host;
    private readonly GuiReporter _reporter;
    private readonly GameResolver _resolver;
    private readonly InstallLocator _locator;
    private readonly ServerBrowser _browser;
    private CancellationTokenSource? _join;
    private CancellationTokenSource? _follow;
    private DispatcherTimer? _hide;
    private bool _visible;
    private bool _queued;
    private Func<int?>? _waiting;
    private int _joinId;
    private int? _position;
    private int? _total;
    private string _heading = "";
    private string? _server;
    private string? _game;
    private Bitmap? _cover;
    private JoinStep? _find, _reserve, _queue, _start, _connect, _load, _play, _partner;
    private bool _coop;

    private readonly AppUi _ui;

    public JoinStatusViewModel(AppHost host, GuiReporter reporter, GameResolver resolver, InstallLocator locator, ServerBrowser browser, AppUi ui)
    {
        _ui = ui;
        _host = host;
        _reporter = reporter;
        _resolver = resolver;
        _locator = locator;
        _browser = browser;
        CancelCommand = new Command(Cancel);
        CloseCommand = new Command(Close);
    }

    public ObservableCollection<JoinStep> Steps { get; } = new();

    public JoinStep? CurrentStep =>
        Steps.FirstOrDefault(s => s.IsFailed) ?? Steps.FirstOrDefault(s => s.IsCurrent) ?? Steps.LastOrDefault(s => s.IsDone);

    public bool IsVisible { get => _visible; private set => Set(ref _visible, value); }

    public string Heading { get => _heading; private set => Set(ref _heading, value); }

    public string? Server { get => _server; private set { if (Set(ref _server, value)) OnPropertyChanged(nameof(HasServer)); } }
    public bool HasServer => !string.IsNullOrEmpty(Server);

    public Bitmap? Cover { get => _cover; private set { if (Set(ref _cover, value)) OnPropertyChanged(nameof(HasCover)); } }
    public bool HasCover => Cover is not null;

    public bool IsFailed => Steps.Any(s => s.IsFailed);
    public bool IsDone => _play?.IsDone == true;

    public bool CanCancel => _join is not null && !_coop && !IsFailed && (_find?.IsCurrent == true || _reserve?.IsCurrent == true || _queue?.IsCurrent == true);
    public string CancelText => _queue?.IsCurrent == true ? "Leave queue" : "Cancel";
    public bool CanClose => !CanCancel;

    public string? ServerGuid { get => _serverGuid; private set { if (Set(ref _serverGuid, value)) OnPropertyChanged(nameof(CanOpenServer)); } }

    public string? Game => _game;

    public bool CanOpenServer => _game is not null && ServerGuid is not null;
    private string? _serverGuid;

    public bool IsQueued => _queue?.IsCurrent == true && IsVisible;
    public int? Position => _position;

    public bool IsJoining => IsVisible && !IsFailed && !IsDone;

    public Command CancelCommand { get; }
    public Command CloseCommand { get; }

    public async Task RunAsync(string first, string? server, Func<IReporter, CancellationToken, Task<bool>> join, Func<int?>? waiting = null,
        bool window = true)
    {
        if (!window)
        {
            try { await join(_reporter, CancellationToken.None); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException)
            {
                _reporter.Warn(ex.Message);
            }
            return;
        }
        if (IsQueued && await _ui.AskAsync("Leave your queue?",
                $"You're waiting in the queue for {Server ?? "a server"}{(_position is { } p ? $" (position {p})" : "")}. Joining another server gives that place up.",
                new DialogChoice("Stay in the queue"), new DialogChoice("Leave and join", Primary: true)) != "Leave and join") return;
        _waiting = waiting;
        TryCancel(_join);
        TryCancel(_follow);
        using var cancel = new CancellationTokenSource();
        _join = cancel;
        Begin(first, server);
        var id = ++_joinId;
        var reporter = new JoinReporter(_reporter, update => { if (id == _joinId) OnUpdate(update); });
        bool ok;
        try { ok = await join(reporter, cancel.Token); }
        catch (OperationCanceledException) { ok = false; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            ok = false;
            if (_join == cancel) Fail(ex.Message);
        }
        if (_join != cancel) return;
        _join = null;
        if (cancel.IsCancellationRequested) { Close(); return; }
        if (!ok && !IsFailed) Fail(_reporter.LastWarning ?? "It didn't work.");
        else if (ok && _find is { IsCurrent: true } && Steps.All(step => step == _find || step.State == StepState.Pending)) HandedOver();
        Changed();
    }

    public void Waiting(string heading, string step)
    {
        if (_join is not null) return;
        Begin(step, null);
        Heading = heading;
    }

    public void StopWaiting()
    {
        if (_join is null && _find is { IsCurrent: true } && Heading == "Starting from Discord") Close();
    }

    private void HandedOver()
    {
        foreach (var step in Steps.Where(step => step != _find).ToList()) Steps.Remove(step);
        _find!.Title = "Handed to the game";
        _find.Detail = "It joins from here; Snow can't follow its loading.";
        _find.State = StepState.Done;
        _play!.State = StepState.Done;
        Heading = "Joining";
        _hide?.Stop();
        _hide = new DispatcherTimer { Interval = DoneShown };
        _hide.Tick += (_, _) => Close();
        _hide.Start();
    }

    public async Task RunCoopAsync(GameProfile bf3, string what, Func<IReporter, CancellationToken, Task<bool>> start)
    {
        if (IsQueued && await _ui.AskAsync("Leave your queue?",
                $"You're waiting in the queue for {Server ?? "a server"}{(_position is { } p ? $" (position {p})" : "")}. Starting co-op gives that place up.",
                new DialogChoice("Stay in the queue"), new DialogChoice("Leave and start co-op", Primary: true)) != "Leave and start co-op") return;
        TryCancel(_join);
        TryCancel(_follow);
        using var cancel = new CancellationTokenSource();
        _join = cancel;
        BeginCoop(what);
        UiTask.Run(LoadCoverAsync(bf3.Id));
        var since = DateTimeOffset.UtcNow.AddSeconds(-5);
        bool ok;
        try { ok = await start(_reporter.Background, cancel.Token); }
        catch (OperationCanceledException) { ok = false; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            ok = false;
            if (_join == cancel) Fail(ex.Message);
        }
        if (_join != cancel) return;
        _join = null;
        if (cancel.IsCancellationRequested) { Close(); return; }
        if (!ok) { if (!IsFailed) Fail(_reporter.LastWarning ?? "Co-op didn't start."); return; }
        Advance(_start!);
        UiTask.Run(FollowCoopAsync(bf3, since));
    }

    private void BeginCoop(string what)
    {
        _hide?.Stop();
        _coop = true;
        _queued = false;
        _position = null;
        _total = null;
        Steps.Clear();
        _reserve = _queue = _connect = null;
        Steps.Add(_find = new JoinStep("Starting co-op on Battlelog") { State = StepState.Current });
        Steps.Add(_start = new JoinStep("Starting the game"));
        Steps.Add(_partner = new JoinStep("Looking for a co-op partner") { Detail = "The game stays hidden until a match is found" });
        Steps.Add(_load = new JoinStep("Loading the level"));
        Steps.Add(_play = new JoinStep("In game"));
        Heading = "Co-op";
        ServerGuid = null;
        Server = what;
        Cover = null;
        _game = null;
        IsVisible = true;
        Changed();
    }

    private async Task FollowCoopAsync(GameProfile bf3, DateTimeOffset since)
    {
        TryCancel(_follow);
        using var follow = _follow = new CancellationTokenSource();
        var token = follow.Token;
        try
        {
            var exe = _locator.Locate(bf3, null)?.ExecutablePath;
            bool Running() => exe is null || GameLauncher.IsRunning(exe);
            GameStatus? Fresh(GameStatus? status) => status is not null && status.At >= since ? status : null;
            var deadline = DateTime.UtcNow.AddMinutes(2);
            while (!Running())
            {
                if (DateTime.UtcNow > deadline) { Fail("The game didn't start."); return; }
                await Task.Delay(1000, token);
            }
            while (true)
            {
                if (!Running()) { Fail(Fresh(_host.GameError(bf3.Id))?.Error ?? "The game closed."); return; }
                var status = Fresh(_host.GameStatus(bf3.Id));
                if (status?.Error is { } error) { Fail(error); return; }
                if (status?.IsPlaying == true) break;
                if (status?.IsLoading == true) { if (!_load!.IsCurrent) Advance(_load); }
                else if (status?.IsMatchmaking == true && !_partner!.IsCurrent && !_load!.IsCurrent) Advance(_partner);
                await Task.Delay(500, token);
            }
            Advance(_play!);
            _play!.State = StepState.Done;
            Heading = "In game";
            Changed();
            _hide?.Stop();
            _hide = new DispatcherTimer { Interval = DoneShown };
            _hide.Tick += (_, _) => Close();
            _hide.Start();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_follow == follow) _follow = null;
        }
    }

    public void Step(string title, string? detail = null)
    {
        if (_find is null) return;
        _find.Title = title;
        _find.Detail = detail;
    }

    private void Begin(string first, string? server)
    {
        _hide?.Stop();
        _coop = false;
        _partner = null;
        _queued = false;
        _position = null;
        _total = null;
        Steps.Clear();
        Steps.Add(_find = new JoinStep(first) { State = StepState.Current });
        Steps.Add(_reserve = new JoinStep("Reserving a spot"));
        _queue = null;
        Steps.Add(_start = new JoinStep("Starting the game"));
        Steps.Add(_connect = new JoinStep("Connecting to the server"));
        Steps.Add(_load = new JoinStep("Loading the level"));
        Steps.Add(_play = new JoinStep("In game"));
        Heading = "Joining";
        ServerGuid = null;
        Server = server?.Trim();
        Cover = null;
        _game = null;
        IsVisible = true;
        Changed();
    }

    private void OnUpdate(JoinUpdate update)
    {
        if (!IsVisible || _find is null) return;
        if (update.Server is { Length: > 0 } server) Server = server.Trim();
        if (update.Game is { } game && game != _game) { _game = game; OnPropertyChanged(nameof(CanOpenServer)); UiTask.Run(LoadCoverAsync(game)); }
        if (update.ServerGuid is { } serverGuid) ServerGuid = serverGuid;
        switch (update.Stage)
        {
            case JoinStage.StartingSteam when _reserve is not null && Steps.Contains(_reserve):
                var steam = new JoinStep("Starting Steam");
                Steps.Insert(Steps.IndexOf(_reserve), steam);
                Advance(steam);
                break;
            case JoinStage.Reserving:
                Advance(_reserve!);
                break;
            case JoinStage.Queued:
                if (_queue is null)
                {
                    _queue = new JoinStep("Waiting in the queue");
                    Steps.Insert(Steps.IndexOf(_start!), _queue);
                }
                Advance(_queue);
                _queued = true;
                if (update.QueuePosition is { } position) _position = position;
                if (update.QueueTotal is { } total) _total = total;
                ShowPosition();
                break;
            case JoinStage.Launching or JoinStage.Switching:
                if (_queue is not null) _queue.Detail = null;
                _start!.Title = update.Stage == JoinStage.Switching ? $"Switching {update.Detail ?? "the game"} to the server" : $"Starting {update.Detail ?? "the game"}";
                Advance(_start);
                if (update.Game is { } g && update.ServerGuid is { } guid) UiTask.Run(FollowAsync(g, guid, switching: update.Stage == JoinStage.Switching));
                break;
            case JoinStage.Failed:
                Fail(update.Detail ?? "It didn't work.");
                break;
        }
        Changed();
    }

    public void QueueCountChanged()
    {
        if (_queue?.IsCurrent == true) ShowPosition();
    }

    private void ShowPosition()
    {
        if (_queue is null) return;
        if (_position is not { } position) { _queue.Detail = "Battlelog tells the place as it moves"; return; }
        var waiting = Math.Max(position, _total ?? _waiting?.Invoke() ?? 0);
        _queue.Detail = $"Position {position} of {waiting}";
    }

    private async Task FollowAsync(string game, string serverGuid, bool switching)
    {
        TryCancel(_follow);
        using var follow = _follow = new CancellationTokenSource();
        var token = follow.Token;
        var since = DateTimeOffset.UtcNow.AddSeconds(-5);
        try
        {
            var profile = await _resolver.ResolveAsync(game, null, token);
            var exe = profile is null ? null : _locator.Locate(profile, null)?.ExecutablePath;
            bool Running() => exe is null || GameLauncher.IsRunning(exe);
            GameStatus? Fresh(GameStatus? status) => status is not null && status.At >= since ? status : null;
            GameStatus? Status() => profile is null ? null : Fresh(_host.GameStatus(profile.Id));
            string Closed() => (profile is null ? null : Fresh(_host.GameError(profile.Id))?.Error) ?? "The game closed.";

            if (!switching)
            {
                var deadline = DateTime.UtcNow.AddMinutes(2);
                while (!Running())
                {
                    if (DateTime.UtcNow > deadline) { Fail("The game didn't start."); return; }
                    await Task.Delay(1000, token);
                }
            }
            Advance(_connect!);

            var onServer = _browser.WaitOnServerAsync(game, serverGuid, since, TimeSpan.FromMinutes(3), token);
            DateTime? loadingSince = null;
            DateTime? goneSince = null;
            var restarted = !switching;
            while (true)
            {
                if (!Running())
                {
                    if (restarted) { Fail(Closed()); return; }
                    goneSince ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - goneSince > RestartWithin) { Fail(Closed()); return; }
                    await Task.Delay(500, token);
                    continue;
                }
                if (goneSince is not null && !restarted)
                {
                    restarted = true;
                    since = DateTimeOffset.UtcNow;
                }
                var status = Status();
                if (!restarted && status?.ErrorCode?.StartsWith("ERR_DISCONNECT", StringComparison.Ordinal) == true) status = null;
                if (status?.Error is { } error) { Fail(error); return; }
                if (status?.IsPlaying == true) break;
                if (status?.IsLoading == true || (status is null && onServer.IsCompleted))
                {
                    if (!_load!.IsCurrent) Advance(_load);
                    loadingSince ??= DateTime.UtcNow;
                    if (status is null && DateTime.UtcNow - loadingSince >= LoadingFor) break;
                }
                if (onServer.IsCompleted) await Task.Delay(500, token);
                else await Task.WhenAny(onServer, Task.Delay(500, token));
                token.ThrowIfCancellationRequested();
            }
            Advance(_play!);
            _play!.State = StepState.Done;
            Heading = "In game";
            Changed();
            _hide?.Stop();
            _hide = new DispatcherTimer { Interval = DoneShown };
            _hide.Tick += (_, _) => Close();
            _hide.Start();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_follow == follow) _follow = null;
        }
    }

    private void Advance(JoinStep step)
    {
        foreach (var s in Steps)
        {
            if (s == step) break;
            if (s.State is StepState.Current or StepState.Pending) s.State = StepState.Done;
        }
        step.State = StepState.Current;
        Changed();
    }

    private void Fail(string why)
    {
        var at = Steps.FirstOrDefault(s => s.IsCurrent) ?? Steps.LastOrDefault(s => s.IsDone) ?? _find;
        if (at is null) return;
        at.State = StepState.Failed;
        at.Detail = why;
        Heading = _coop ? "Co-op didn't start" : "Couldn't join";
        TryCancel(_follow);
        Changed();
    }

    private async Task LoadCoverAsync(string game)
    {
        var slug = KnownGames.ByAlias(game)?.Slug ?? game;
        var file = Path.Combine(LibraryService.DefaultArtDirectory, slug, "cover.jpg");
        if (!File.Exists(file)) return;
        try { Cover = await Task.Run(() => Bitmap.DecodeToWidth(File.OpenRead(file), 96)); }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { }
    }

    private void Cancel()
    {
        if (_queued && _queue?.IsCurrent == true) _reporter.Info("Left the server's queue.");
        TryCancel(_join);
    }

    private void Close()
    {
        _hide?.Stop();
        TryCancel(_follow);
        IsVisible = false;
        ServerGuid = null;
        Changed();
    }

    private static void TryCancel(CancellationTokenSource? source)
    {
        try { source?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        TryCancel(_join);
        TryCancel(_follow);
    }

    private void Changed()
    {
        foreach (var n in new[] { nameof(IsFailed), nameof(IsDone), nameof(CanCancel), nameof(CancelText), nameof(CanClose), nameof(IsQueued), nameof(Position), nameof(IsJoining), nameof(CurrentStep) })
            OnPropertyChanged(n);
    }
}
