using Avalonia.Threading;
using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public enum Page { Library, Servers, Reports, Downloads, Settings, Player, Logs }

public sealed class MainViewModel : ObservableObject
{
    private static readonly string[] AvatarColors = { "#3A5A86", "#7A4E2E", "#4E6B3A", "#6B3A6B", "#2E6B6B", "#86503A" };

    private readonly SnowSession _session;
    private readonly EaPlayMembership _eaPlay;
    private readonly GamePages _gamePages;
    private readonly FriendsHub _friendsHub;
    private readonly ISettingsStore _settingsStore;
    private readonly AvatarStore _avatarStore;
    private readonly AppHost _host;
    private Page _page = Page.Library;
    private string _playerName = "";
    private GameViewModel? _game;
    private DialogViewModel? _dialog;

    public MainViewModel(SnowSession session, LibraryViewModel library, DownloadsViewModel downloads, SettingsViewModel settings, ServersViewModel servers, FriendsViewModel friends, NotificationsViewModel notifications, GamePages gamePages, AppHost host, GuiReporter reporter, AppUi ui,
        FriendsHub friendsHub, AvatarStore avatarStore, JoinStatusViewModel join, ISettingsStore settingsStore, ServerListCache serverList, AppNavigation navigation, GameOwners owners, ReportsViewModel reports, PlayerViewModel player, EaPlayMembership eaPlay, LogsViewModel logs, ToastFeed toasts, ChatViewModel chat)
    {
        Chat = chat;
        _eaPlay = eaPlay;
        Logs = logs;
        Toasts = toasts;
        navigation.PageRequested += page => { CloseGame(); CurrentPage = page; };
        owners.Switch = settings.SwitchForStartAsync;
        owners.DownloadsActive = () => host.Jobs.Any(j => j.State is Snow.App.JobState.Running or Snow.App.JobState.Queued);
        _settingsStore = settingsStore;
        _friendsOpen = settingsStore.Load().FriendsPanel;
        _serverList = serverList;
        Join = join;
        _friendsHub = friendsHub;
        _avatarStore = avatarStore;
        Downloads = downloads;
        downloads.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(DownloadsViewModel.ActivePercent)) OnPropertyChanged(nameof(DownloadsTip)); };
        Settings = settings;
        Servers = servers;
        Friends = friends;
        Notifications = notifications;
        _session = session;
        _gamePages = gamePages;
        _host = host;
        Library = library;
        Reports = reports;
        Player = player;
        player.Closed += () => { if (CurrentPage == Page.Player) CurrentPage = _beforePlayer; };
        NavigateCommand = new Command(p =>
        {
            if (p is not Page page) return;
            CloseGame();
            CurrentPage = page;
        });
        library.OpenRequested += OpenGame;
        library.Replaced += (old, now) => { if (_game?.Shows(old) == true) OpenGame(now); };
        library.Loaded += UpdateServers;
        library.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LibraryViewModel.HasError)) UpdateServers(); };
        library.Loaded += () => UiTask.Run(OfferPingFixAsync());
        library.Loaded += () => UiTask.Run(OfferEaStubAsync());
        settings.SidebarChanged += UpdateServers;
        settings.DebugChanged += () =>
        {
            OnPropertyChanged(nameof(ShowLogs));
            if (!ShowLogs && CurrentPage == Page.Logs) CurrentPage = Page.Settings;
        };
        settings.AccountChanged += OnAccountChangedAsync;
        host.Changed += () => { _game?.Refresh(); Library.RefreshPlaying(); StatusChanged(); };
        SetPresenceCommand = new Command(p => { if (p is PresenceMode mode) UiTask.Run(SetPresenceAsync(mode)); });
        SignInCommand = new Command(() => UiTask.Run(Settings.SignInAsync(null)));
        OpenAccountsCommand = new Command(() => { CloseGame(); CurrentPage = Page.Settings; Settings.Section = SettingsSection.Accounts; });
        OpenSettingsCommand = new Command(() => { CloseGame(); CurrentPage = Page.Settings; Settings.Section = SettingsSection.General; });
        OpenCurrentServerCommand = new Command(() => { if (_host.Host?.Server is { } play) ShowServer(play.Game, play.Server); });
        OpenJoinServerCommand = new Command(() => { if (Join.Game is { } game && Join.ServerGuid is { } guid) ShowServer(game, guid); });
        navigation.ServerRequested += ShowServer;
        navigation.ReportsRequested += ShowReports;
        navigation.PlayerRequested += ShowPlayer;
        ui.Ask = AskAsync;
        ui.AskText = AskTextAsync;
        ui.AskInstall = AskInstallAsync;
        ui.AskCoop = AskCoopAsync;
    }

    private bool _pingOffered;
    private readonly TaskCompletionSource _windowOpened = new();
    private Task _dialogsBefore = Task.CompletedTask;

    public void WindowOpened() => _windowOpened.TrySetResult();

    private async Task OfferPingFixAsync()
    {
        if (_pingOffered || !SystemFixes.CanAsk || SystemFixes.PingWorks || _settingsStore.Load().PingHintDismissed) return;
        if (!Library.OwnedGameIds.Any(GameResolver.HasBattlelogJoin)) return;
        _pingOffered = true;
        await _windowOpened.Task;
        var answer = await AskAsync("In-game ping doesn't work on this system",
            "Battlefield measures your ping to servers, but this system only lets programs with admin rights ping. " +
            "Snow can allow pings for everyone; it asks for your password once. You can undo it in Settings → Battlefield.",
            [new DialogChoice("Don't ask again"), new DialogChoice("Not now"), new DialogChoice("Fix it", Primary: true)]);
        if (answer == "Don't ask again") _settingsStore.Update(s => s with { PingHintDismissed = true });
        else if (answer == "Fix it")
        {
            if (await SystemFixes.SetPingAsync(true)) ShowStatus(new StatusMessage("In-game ping fixed: restart a running game to see it.", false, DateTime.Now));
        }
    }

    private bool _eaStubOffered;

    private async Task OfferEaStubAsync()
    {
        if (_eaStubOffered || !SystemFixes.EaStubMissing || _settingsStore.Load().EaStubHintDismissed) return;
        if (Program.StartLink is { } link && (Program.IsLaunchLink(link) || Snow.Core.Platform.DiscordLaunchScheme.IsLink(link))) return;
        if (Library.OwnedGameIds.Count == 0) return;
        _eaStubOffered = true;
        await _windowOpened.Task;
        var answer = await AskAsync("Games would open the EA app",
            "Your games look for the EA app and start it instead of talking to Snow. Snow can point them at itself, " +
            "so they launch without the EA app; Windows asks for admin rights once. Undo it any time with: snow stub-ea off",
            [new DialogChoice("Don't ask again"), new DialogChoice("Not now"), new DialogChoice("Fix it", Primary: true)]);
        if (answer == "Don't ask again") _settingsStore.Update(s => s with { EaStubHintDismissed = true });
        else if (answer == "Fix it")
        {
            ShowStatus(await SystemFixes.ApplyEaStubAsync() is { } problem
                ? new StatusMessage($"The EA app is still set to start with your games: {problem}", true, DateTime.Now)
                : new StatusMessage("Games now launch without the EA app.", false, DateTime.Now));
        }
    }

    public DialogViewModel? Dialog { get => _dialog; private set { if (Set(ref _dialog, value)) OnPropertyChanged(nameof(HasDialog)); } }

    public bool HasDialog => Dialog is not null;

    private InstallDialogViewModel? _installDialog;

    public InstallDialogViewModel? InstallDialog
    {
        get => _installDialog;
        private set { if (Set(ref _installDialog, value)) OnPropertyChanged(nameof(HasInstallDialog)); }
    }

    public bool HasInstallDialog => InstallDialog is not null;

    public ToastFeed Toasts { get; }


    private async Task<string?> AskAsync(string title, string text, IReadOnlyList<DialogChoice> choices)
    {
        var dialog = new DialogViewModel(title, text, choices);
        await ShowInTurnAsync(dialog);
        return await dialog.Answer;
    }

    private async Task<(string? Choice, string Text)> AskTextAsync(string title, string text, DialogInput field, IReadOnlyList<DialogChoice> choices)
    {
        var dialog = new DialogViewModel(title, text, choices, field);
        await ShowInTurnAsync(dialog);
        return (await dialog.Answer, dialog.Input);
    }

    private CoopDialogViewModel? _coopDialog;

    public CoopDialogViewModel? CoopDialog
    {
        get => _coopDialog;
        private set { if (Set(ref _coopDialog, value)) OnPropertyChanged(nameof(HasCoopDialog)); }
    }

    public bool HasCoopDialog => CoopDialog is not null;

    private async Task<CoopChoice?> AskCoopAsync(CoopDialogViewModel dialog)
    {
        await ShowInTurnAsync(dialog.Answer, () => CoopDialog = dialog, () => { if (CoopDialog == dialog) CoopDialog = null; });
        return await dialog.Answer;
    }

    private async Task<bool> AskInstallAsync(InstallDialogViewModel dialog)
    {
        await ShowInTurnAsync(dialog.Answer, () => InstallDialog = dialog, () => { if (InstallDialog == dialog) InstallDialog = null; });
        return await dialog.Answer;
    }

    private Task ShowInTurnAsync(DialogViewModel dialog) =>
        ShowInTurnAsync(dialog.Answer, () => Dialog = dialog, () => { if (Dialog == dialog) Dialog = null; });

    private async Task ShowInTurnAsync(Task answer, Action show, Action hide)
    {
        var before = _dialogsBefore;
        _dialogsBefore = answer.ContinueWith(_ => { }, TaskScheduler.Default);
        await before;
        show();
        _ = answer.ContinueWith(_ => Dispatcher.UIThread.Post(hide), TaskScheduler.Default);
    }

    private void ShowStatus(StatusMessage message) => Toasts.Show(message);

    public void OpenGame(GameTileViewModel tile)
    {
        _game?.Detach();
        _game = _gamePages.Create(tile, CloseGame);
        _game.InstallChanged += Library.Relocate;
        UiTask.Run(_game.LoadAsync());
        CurrentPage = Page.Library;
        OnPropertyChanged(nameof(Content));
    }

    private void CloseGame()
    {
        if (_game is null) return;
        _game.Detach();
        _game = null;
        OnPropertyChanged(nameof(Content));
    }

    public LibraryViewModel Library { get; }

    public JoinStatusViewModel Join { get; }
    public DownloadsViewModel Downloads { get; }
    public SettingsViewModel Settings { get; }
    public ServersViewModel Servers { get; }
    public FriendsViewModel Friends { get; }

    private bool _friendsOpen;
    private bool _friendsOpenNarrow;
    private bool _isNarrow;

    public bool ShowFriends => (_isNarrow ? _friendsOpenNarrow : _friendsOpen) && !NeedsSignIn;

    public bool IsNarrow
    {
        get => _isNarrow;
        set
        {
            if (!Set(ref _isNarrow, value)) return;
            _friendsOpenNarrow = false;
            OnPropertyChanged(nameof(ShowFriends));
        }
    }

    public Command ToggleFriendsCommand => field ??= new Command(() =>
    {
        if (_isNarrow) _friendsOpenNarrow = !_friendsOpenNarrow;
        else
        {
            _friendsOpen = !_friendsOpen;
            _settingsStore.Update(s => s with { FriendsPanel = _friendsOpen });
        }
        OnPropertyChanged(nameof(ShowFriends));
        if (ShowFriends) UiTask.Run(Friends.LoadAsync());
    });

    public NotificationsViewModel Notifications { get; }
    public ChatViewModel Chat { get; }
    public ReportsViewModel Reports { get; }
    public PlayerViewModel Player { get; }

    public LogsViewModel Logs { get; }

    public bool ShowLogs => Settings.Debug;

    public bool IsLogs => _page == Page.Logs;

    public Command NavigateCommand { get; }

    public Page CurrentPage
    {
        get => _page;
        set
        {
            if (!Set(ref _page, value)) return;
            OnPropertyChanged(nameof(IsLibrary));
            OnPropertyChanged(nameof(IsServers));
            Servers.SetVisible(value == Page.Servers);
            OnPropertyChanged(nameof(IsReports));
            if (value == Page.Reports) UiTask.Run(Reports.LoadAsync());
            OnPropertyChanged(nameof(IsDownloads));
            OnPropertyChanged(nameof(IsLogs));
            if (value == Page.Logs) Logs.Refresh();
            OnPropertyChanged(nameof(IsSettings));
            OnPropertyChanged(nameof(Content));
            }
    }


    public object Content => _page switch
    {
        Page.Library => (object?)_game ?? Library,
        Page.Downloads => Downloads,
        Page.Settings => Settings,
        Page.Servers => Servers,
        Page.Reports => Reports,
        Page.Player => Player,
        Page.Logs => Logs,
        _ => throw new InvalidOperationException($"No view for page {_page}."),
    };

    public bool ShowServers { get; private set; }

    public bool ShowReportsPage { get; private set; }

    private void UpdateServers()
    {
        var owned = Library.OwnedGameIds;
        Servers.SetOwned(owned, Library.Error);
        ShowServers = Settings.SidebarShow || (Settings.SidebarAutomatic && owned.Any(GameResolver.HasBattlelogJoin));
        OnPropertyChanged(nameof(ShowServers));
        if (!ShowServers && CurrentPage == Page.Servers) CurrentPage = Page.Library;
        ShowReportsPage = owned.Any(Snow.Core.Battlelog.BattleReports.Games.Contains);
        OnPropertyChanged(nameof(ShowReportsPage));
        if (!ShowReportsPage && CurrentPage == Page.Reports) CurrentPage = Page.Library;
    }

    public string DownloadsTip => Downloads.Active is { } a ? $"Downloads Â· {a.Name} {a.PercentText}" : "Downloads";

    public bool IsLibrary => _page == Page.Library;
    public bool IsServers => _page == Page.Servers;
    public bool IsReports => _page == Page.Reports;
    public bool IsDownloads => _page == Page.Downloads;
    public bool IsSettings => _page == Page.Settings;

    private PresenceMode PresenceNow => _host.Host?.Presence ?? _settingsStore.Load().Presence;

    public bool IsPlaying => _host.Sessions.Count > 0;

    public string StatusColor => PresenceNow switch
    {
        PresenceMode.Away => AwayColor,
        PresenceMode.Online => IsPlaying ? "#3B8FF5" : "#4CC38A",
        _ => "#8A929E",
    };

    public const string AwayColor = "#E5A13A";

    public string StatusText => PresenceNow switch
    {
        PresenceMode.Invisible => "Invisible",
        PresenceMode.Off => "Offline",
        PresenceMode.Away => _host.Sessions is { Count: > 0 } ? "Away · " + string.Join(" & ", _host.Sessions.Select(r => r.Game.Id == "vu" ? "Venice Unleashed" : LibraryViewModel.CleanName(r.Game.DisplayName))) : "Away",
        _ => _host.Sessions is { Count: > 0 } running
            ? "Playing " + string.Join(" & ", running.Select(r => r.Game.Id == "vu" ? "Venice Unleashed" : LibraryViewModel.CleanName(r.Game.DisplayName)))
            : "Online",
    };

    public bool IsOnlineMode => PresenceNow == PresenceMode.Online;
    public bool IsInvisibleMode => PresenceNow == PresenceMode.Invisible;
    public bool IsAwayMode => PresenceNow == PresenceMode.Away;
    public bool IsOfflineMode => PresenceNow == PresenceMode.Off;

    public Command SetPresenceCommand { get; private set; } = null!;
    public Command OpenAccountsCommand { get; private set; } = null!;

    private bool _needsSignIn;

    public bool NeedsSignIn { get => _needsSignIn; private set { if (Set(ref _needsSignIn, value)) OnPropertyChanged(nameof(ShowFriends)); } }

    public Command SignInCommand { get; private set; } = null!;
    public Command OpenSettingsCommand { get; private set; } = null!;

    private readonly ServerListCache _serverList;

    public System.Collections.ObjectModel.ObservableCollection<PlayingRow> PlayingRows { get; } = new();
    public bool HasPlayingRows => PlayingRows.Count > 0;

    public Command OpenCurrentServerCommand { get; private set; } = null!;

    public Command OpenJoinServerCommand { get; private set; } = null!;

    public void ShowServer(string game, string guid)
    {
        CloseGame();
        CurrentPage = Page.Servers;
        Servers.ShowServer(game, guid);
    }

    private Page _beforePlayer = Page.Library;

    public void ShowPlayer(string? pd, string name)
    {
        if (CurrentPage != Page.Player) _beforePlayer = CurrentPage;
        Player.Show(pd, name);
        CurrentPage = Page.Player;
    }

    public void ShowReports(string? game, AccountBattleReport? report)
    {
        CloseGame();
        Reports.ShowGame(game, report);
        CurrentPage = Page.Reports;
    }

    public async Task RefreshServerAsync()
    {
        var sessions = _host.Sessions.Where(s => s.Server is not null).ToList();
        var rows = sessions.Select(s => new PlayingRow(
            s.Game.Id == "vu" ? "Venice Unleashed" : LibraryViewModel.CleanName(s.Game.DisplayName),
            s.Server?.ServerName, null,
            s.Server is { Game: "bf3" or "bf4" or "bfh" or "vu" } play ? new Command(() => ShowServer(play.Game, play.Server)) : null)).ToList();
        Show(rows);
        for (var i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].Server is not { } play) continue;
            var server = await _serverList.FindAsync(play.Game, play.Server, TimeSpan.FromMinutes(1));
            if (server is not null) rows[i] = rows[i] with { Server = rows[i].Server ?? server.Name, Detail = ServerListCache.Describe(server) };
        }
        if (!_host.Sessions.Where(s => s.Server is not null).SequenceEqual(sessions)) return;
        Show(rows);

        void Show(List<PlayingRow> list)
        {
            PlayingRows.Clear();
            foreach (var row in list) PlayingRows.Add(row);
            OnPropertyChanged(nameof(HasPlayingRows));
        }
    }

    private void StatusChanged()
    {
        UiTask.Run(RefreshServerAsync());
        foreach (var n in new[] { nameof(IsPlaying), nameof(StatusColor), nameof(StatusText), nameof(IsOnlineMode), nameof(IsInvisibleMode), nameof(IsOfflineMode), nameof(IsAwayMode) })
            OnPropertyChanged(n);
    }

    private async Task SetPresenceAsync(PresenceMode mode)
    {
        _settingsStore.Update(s => s with { Presence = mode });
        if (_host.Host is { } host) await host.SetPresenceAsync(mode);
        StatusChanged();
    }

    public AvatarView? Avatar { get => _avatar; private set => Set(ref _avatar, value); }
    private AvatarView? _avatar;

    public string PlayerName { get => _playerName; private set { if (Set(ref _playerName, value)) { OnPropertyChanged(nameof(Initial)); OnPropertyChanged(nameof(AvatarColor)); } } }

    public string Initial => PlayerName.Length > 0 ? PlayerName[..1].ToUpperInvariant() : "";

    public string AvatarColor => AvatarColors[(int)((uint)PlayerName.Aggregate(17, (h, c) => h * 31 + c) % AvatarColors.Length)];

    public async Task LoadAsync(bool startHost = true)
    {
        var account = _session.GetAccountAsync();
        var library = Library.LoadAsync();
        var host = startHost ? _host.StartAsync() : Task.CompletedTask;
        UiTask.Run(Friends.LoadAsync());
        UiTask.Run(Settings.LoadAccountsAsync());
        ShowAccount(await account);
        await Task.WhenAll(library, host);
    }

    private int _accountVersion;

    private void ShowAccount(Snow.Core.Auth.StoredAccount? me)
    {
        var version = ++_accountVersion;
        Avatar = null;
        PlayerName = me?.DisplayName ?? "";
        NeedsSignIn = me is null;
        Membership = null;
        if (me is not null) UiTask.Run(LoadOwnAvatarAsync(PlayerName, version));
        if (me is not null) UiTask.Run(LoadMembershipAsync(me.Id, version));
    }

    public string? Membership { get => _membership; private set { if (Set(ref _membership, value)) OnPropertyChanged(nameof(HasMembership)); } }
    private string? _membership;
    public bool HasMembership => Membership is not null;

    private async Task LoadMembershipAsync(string accountId, int version)
    {
        var play = await Task.Run(() => _eaPlay.GetAsync(accountId));
        if (version == _accountVersion) Membership = play?.Describe();
    }

    private async Task LoadOwnAvatarAsync(string name, int version)
    {
        Snow.Content.Social.EaPlayer? me = null;
        try
        {
            me = await Task.Run(() => _friendsHub.GetMeAsync());
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException or System.Text.Json.JsonException) { }
        if (version != _accountVersion || me is null) return;
        Avatar = new AvatarView(_avatarStore, me.Pd, name, me.AvatarUrl, null);
    }

    private async Task OnAccountChangedAsync()
    {
        ShowAccount(await _session.GetAccountAsync());
        Servers.AccountChanged();
        UiTask.Run(Friends.ReloadForAccountAsync());
        UiTask.Run(Library.LoadAsync());
        await _host.RestartAsync();
        StatusChanged();
    }
}

public sealed record PlayingRow(string Game, string? Server, string? Detail, Command? Open)
{
    public bool HasServer => Server is not null;
    public bool HasDetail => Detail is not null;
    public bool CanOpen => Open is not null;
}
