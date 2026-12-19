using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using Snow.App;
using Snow.Core.Game;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class ServerGameChoice(string id, string label, Action<ServerGameChoice> choose) : ObservableObject
{
    private bool _checked;

    public string Id => id;
    public string Label => label;

    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (!Set(ref _checked, value)) return;
            if (value) choose(this);
        }
    }
}

public enum ServerChip { All, Favorites, Recent, Friends }

public sealed class ServerItemViewModel(GameServer server, bool favorite, bool recent) : ObservableObject
{
    private bool _selected;

    public GameServer Server { get; private set; } = server;
    public string Name => Server.DisplayName;
    public string Detail => string.Join(" · ", new[] { Server.ModeLabel, Server.MapLabel ?? Server.Map }.Where(x => !string.IsNullOrEmpty(x)));
    public string Players => $"{Server.Players}";
    public string MaxPlayers => $"/{Server.MaxPlayers}";
    public bool IsFull => Server.Players >= Server.MaxPlayers;
    public string Queue => Server.Queue > 0 ? $"+{Server.Queue}" : "";
    public bool HasQueue => Server.Queue > 0;
    public string Ping => Server.Ping is { } p ? $"{p}" : "–";
    public bool HasPassword => Server.Password;
    public bool HasFriends => Server.Friends.Count > 0;
    public string FriendsText => Server.Friends.Count switch { 0 => "", 1 => Server.Friends[0], var n => $"{Server.Friends[0]} +{n - 1}" };
    public bool IsFavorite { get; set; } = favorite;
    public bool IsRecent => recent;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    public string? MatchedPlayer { get => _matchedPlayer; set { if (Set(ref _matchedPlayer, value)) OnPropertyChanged(nameof(HasMatchedPlayer)); } }
    private string? _matchedPlayer;
    public bool HasMatchedPlayer => MatchedPlayer is not null;

    public bool IsCurrent { get => _current; set => Set(ref _current, value); }
    private bool _current;

    public void Update(GameServer server)
    {
        Server = server;
        OnPropertyChanged(string.Empty);
    }
}

public sealed record PlayerRow(int Place, string Name, string Squad, int Score, int Kills, int Deaths, string Ping, bool IsFriend,
    Command OpenProfile, Command Join, bool HasProfile)
{
    public Command? AddFriend { get; init; }

    public Command? Message { get; init; }
    public Command? OpenEaProfile { get; init; }

    public Command? CopyName { get; init; }

    public Command? Block { get; init; }
    public bool CanBlock => !IsMine;

    public string? ClanTag { get; init; }
    public string? AccountName { get; init; }
    public string ClanText => ClanTag is { Length: > 0 } t ? $"[{t}]" : "";
    public string AccountText => AccountName is { Length: > 0 } a && !a.Equals(Name, StringComparison.OrdinalIgnoreCase) ? a : "";

    public bool IsPending { get; init; }

    public Command? WithdrawRequest { get; init; }

    public AvatarView? Avatar { get; init; }

    public RankView? RankIcon { get; init; }
    public bool HasRankIcon => RankIcon is not null;

    public bool IsYou { get; init; }
    public bool IsYourAccount { get; init; }
    public bool IsMine => IsYou || IsYourAccount;
    public bool Joinable { get; init; } = true;
    public bool LeftEarly { get; init; }
    public bool CanJoin => Joinable && !IsMine;
    public bool CanAddFriend => !IsMine && !IsFriend && !IsPending;
    private string? MineText => IsYou ? "You" : IsYourAccount ? "Your account" : null;

    public bool Unteamed { get; init; }

    public PlayerState State { get; init; }

    public string StateText => StateLabel(State);

    internal static string StateLabel(PlayerState state) => state is PlayerState.Playing or PlayerState.TeamUnknown ? "" : ServerPlayer.Label(state);

    public bool HasScores { get; init; } = true;
    public bool HasRanks { get; init; } = true;
    public bool ShowsRank => !HasScores && HasRanks;

    public int Rank { get; init; }
    public bool Premium { get; init; }
    public TimeSpan? OnServer { get; init; }
    public string OnServerText => OnServer is { } t ? Duration(t) : "–";
    public string RankText => Rank > 0 ? $"{Rank}" : "–";

    private static string Duration(TimeSpan t) =>
        t.TotalMinutes < 1 ? "<1m" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes}m" : $"{(int)t.TotalHours}h {t.Minutes:00}m";

    public string Summary => Unteamed
        ? string.Join(" · ", new[] { MineText ?? "", ClanText, AccountText.Length > 0 ? $"EA name {AccountText}" : "", StateText }.Where(x => x.Length > 0))
        : !HasScores ? string.Join(" · ", new[]
        {
            MineText, ClanText.Length > 0 ? ClanText : null, Rank > 0 ? $"Rank {Rank}" : null, Premium ? "Premium" : null,
            OnServer is { } t ? $"on the server for {Duration(t)}" : null, Ping is { Length: > 0 } and not "–" ? $"{Ping} ms" : null,
        }.Where(x => x is not null))
        : string.Join(" · ", new[]
        {
            MineText, SquadText == "–" ? "No squad" : $"Squad {SquadText}", $"{Score:N0} points", $"{Kills}/{Deaths}", Ping is { Length: > 0 } and not "–" ? $"{Ping} ms" : null,
        }.Where(x => x is not null));

    public string Kd => $"{Kills}/{Deaths}";

    public string SquadText => string.IsNullOrWhiteSpace(Squad) || Squad.Equals("No squad", StringComparison.OrdinalIgnoreCase) ? "–" : Squad;
}

public sealed class RotationTileViewModel(RotationEntry entry) : ObservableObject
{
    private Avalonia.Media.Imaging.Bitmap? _picture;

    public string Map => entry.Map;
    public string Mode => entry.Mode ?? "";
    public bool IsCurrent => entry.Current;
    public string? Badge => entry.Current ? "Now" : entry.Next ? "Next" : null;
    public bool HasBadge => Badge is not null;

    public Avalonia.Media.Imaging.Bitmap? Picture { get => _picture; set => Set(ref _picture, value); }
}

public sealed record TeamView(string Name, IReadOnlyList<PlayerRow> Players, int? Tickets)
{
    public bool HasScores => Players.Count == 0 || Players[0].HasScores;
    public bool ShowsRank => !HasScores && (Players.Count == 0 || Players[0].HasRanks);

    public bool Won { get; init; }

    public string Count => Players.Count == 1 ? "1 player" : $"{Players.Count} players";

    public string TicketsText => Tickets is { } t ? (t == 1 ? "1 ticket" : $"{t} tickets") : "";
    public bool HasTickets => Tickets is not null;
}

public sealed class ServersViewModel : ObservableObject, IDisposable
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["bf3"] = "Battlefield 3", ["bf4"] = "Battlefield 4", ["bfh"] = "Hardline", ["bf1"] = "Battlefield 1", ["bfv"] = "Battlefield V", ["vu"] = "Venice Unleashed",
    };

    private readonly ServerListCache _cache;
    private readonly ServerBrowser _browser;
    private readonly GuiReporter _reporter;
    private readonly AppUi _ui;
    private readonly JoinStatusViewModel _join;
    private readonly AppHost _host;
    private readonly GameResolver _resolver;
    private readonly ISettingsStore _settings;
    private readonly List<ServerItemViewModel> _all = new();
    private ServerGameChoice? _game;
    private ServerChip _chip = ServerChip.All;
    private string _search = "";
    private ServerItemViewModel? _selected;
    private bool _isLoading;
    private string? _error;
    private ServerDetails? _details;
    private CancellationTokenSource? _loading;

    public ServersViewModel(ServerListCache cache, ServerBrowser browser, GuiReporter reporter, AppUi ui,
        MapArtStore mapArt, JoinStatusViewModel join, AppHost host, GameResolver resolver, ISettingsStore settings,
        SnowSession session, MapDlcCheck mapCheck, RankIconStore ranks, ServerPasswords passwords, PlayerBlocking blocking, PlayerRequests requests)
    {
        _requests = requests;
        requests.Changed += () => { OnPropertyChanged(nameof(Teams)); OnPropertyChanged(nameof(UnteamedPlayers)); };
        _ranks = ranks;
        _session = session;
        _mapCheck = mapCheck;
        _passwords = passwords;
        _blocking = blocking;
        _mapArt = mapArt;
        _join = join;
        join.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JoinStatusViewModel.IsQueued) or nameof(JoinStatusViewModel.Position) or nameof(JoinStatusViewModel.IsJoining) or nameof(JoinStatusViewModel.ServerGuid))
            {
                { OnPropertyChanged(nameof(JoinText)); OnPropertyChanged(nameof(IsLeaveQueue)); }
                OnPropertyChanged(nameof(CanJoin));
            }
        };
        _ui = ui;
        _cache = cache;
        _browser = browser;
        _reporter = reporter;
        _host = host;
        host.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(MarkCurrent);
        _resolver = resolver;
        _settings = settings;
        Filters = new ServerFilterViewModel(settings, mapCheck);
        Filters.Changed += Refilter;
        ToggleFiltersCommand = new Command(() => IsFilterPanelOpen = !IsFilterPanelOpen);
        _retry = new Avalonia.Threading.DispatcherTimer();
        _retry.Tick += (_, _) => Retry();
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        ChipCommand = new Command(p => { if (p is ServerChip c) Chip = c; });
        RefreshCommand = new Command(() => UiTask.Run(LoadAsync(refresh: true)));
        JoinCommand = new Command(() => UiTask.Run(JoinAsync(false)));
        SpectateCommand = new Command(() => UiTask.Run(JoinAsync(true)));
        FavoriteCommand = new Command(ToggleFavorite);
        BattlelogCommand = new Command(OpenBattlelog);
    }

    public ObservableCollection<ServerGameChoice> Games { get; } = new();

    public void SetOwned(IReadOnlyCollection<string> owned, string? libraryError = null)
    {
        Set(ref _libraryError, libraryError, nameof(NoGamesText));
        var wanted = _settings.Load().ServerGames ?? ServerBrowser.Games.ToList();
        var games = ServerBrowser.Games.Where(g => wanted.Contains(g) && Owns(owned, g)).ToList();
        if (Games.Select(g => g.Id).SequenceEqual(games)) return;
        Games.Clear();
        foreach (var g in games) Games.Add(new ServerGameChoice(g, Names[g], c => Game = c));
        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(IsEmpty));
        if (Game is null || !games.Contains(Game.Id)) Game = Games.FirstOrDefault();
    }

    private static bool Owns(IReadOnlyCollection<string> owned, string game) => game switch
    {
        "vu" => owned.Contains("bf3"),
        "bf1" => owned.Contains("bf1") || owned.Contains("battlefield-1"),
        "bfv" => owned.Contains("bfv") || owned.Contains("battlefield-5"),
        _ => owned.Contains(game),
    };

    public bool HasGames => Games.Count > 0;

    private string? _libraryError;

    public string NoGamesText => _libraryError is { } error
        ? $"{error} Your servers show once Snow knows your games."
        : "None of your games has a server browser. Battlefield 3, 4 and Hardline do.";

    public ServerGameChoice? Game
    {
        get => _game;
        set
        {
            if (!Set(ref _game, value)) return;
            foreach (var g in Games) g.IsChecked = g == value;
            if (value is not null) Filters.ShowGame(value.Id);
            UiTask.Run(LoadAsync());
        }
    }

    public ObservableCollection<ServerItemViewModel> Servers { get; } = new();

    public string Search { get => _search; set { if (Set(ref _search, value)) Refilter(); } }

    public ServerChip Chip
    {
        get => _chip;
        set
        {
            if (!Set(ref _chip, value)) return;
            foreach (var n in new[] { nameof(ChipAll), nameof(ChipFavorites), nameof(ChipRecent), nameof(ChipFriends) }) OnPropertyChanged(n);
            Refilter();
        }
    }

    public bool ChipAll => Chip == ServerChip.All;
    public bool ChipFavorites => Chip == ServerChip.Favorites;
    public bool ChipRecent => Chip == ServerChip.Recent;
    public bool ChipFriends => Chip == ServerChip.Friends;
    public string AllCount => $"{_all.Count}";
    public string FavoritesCount => $"{_all.Count(s => s.IsFavorite)}";
    public string RecentCount => $"{_all.Count(s => s.IsRecent)}";
    public string FriendsCount => $"{_all.Count(s => s.HasFriends)}";
    public Command ChipCommand { get; }
    public Command RefreshCommand { get; }

    public bool IsLoading { get => _isLoading; private set { if (Set(ref _isLoading, value)) OnPropertyChanged(nameof(IsEmpty)); } }
    public string? Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error is not null;
    public bool IsEmpty => HasGames && !IsLoading && !HasError && Servers.Count == 0;

    private string? _showId;

    private void MarkCurrent()
    {
        var on = _host.Sessions.Select(r => r.Server?.Server).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _all) item.IsCurrent = on.Contains(item.Server.Id) && !ListedWithoutYou(item.Server);
        OnPropertyChanged(nameof(SelectedIsCurrent));
        OnPropertyChanged(nameof(JoinTip));
        OnPropertyChanged(nameof(CanJoin));
    }

    private bool ListedWithoutYou(GameServer server)
    {
        if (_you is not { IsCompletedSuccessfully: true } you || you.Result is (null, null)) return false;
        if (ServerListCache.HasPlayersInList(server)) return !server.PlayerList.Any(p => IsYou(p.Name, null));
        return Details is { Players.Count: > 0 } d && string.Equals(d.Server.Id, server.Id, StringComparison.OrdinalIgnoreCase)
               && !d.Players.Any(p => IsYou(p.Name, p.PersonaId));
    }

    public bool SelectedIsCurrent => Selected?.IsCurrent == true;

    public string? JoinTip => SelectedIsCurrent ? "You're already on this server."
        : !SelectedJoinable ? Selected?.Server.Game switch
        {
            "bf1" or "bfv" => ServerBrowser.CantJoinYet(Selected.Server.Game),
            _ => "Snow can't join this server: neither bflist.io nor Battlelog gave its server id.",
        }
        : null;

    private bool SelectedJoinable => Selected?.Server is not { } s || ServerBrowser.CanJoin(s);

    public void ShowServer(string game, string id)
    {
        _search = "";
        OnPropertyChanged(nameof(Search));
        _chip = ServerChip.All;
        OnPropertyChanged(nameof(Chip));
        _showId = id;
        IsFilterPanelOpen = false;
        var choice = Games.FirstOrDefault(g => string.Equals(g.Id, game, StringComparison.OrdinalIgnoreCase));
        if (choice is not null && choice != Game) { Game = choice; return; }
        Refilter();
        if (Servers.FirstOrDefault(s => string.Equals(s.Server.Id, id, StringComparison.OrdinalIgnoreCase)) is { } found) { Selected = found; _showId = null; }
        else UiTask.Run(LoadAsync(refresh: true));
    }

    public async Task LoadAsync(bool refresh = false)
    {
        if (_loading is { } previous) { previous.Cancel(); previous.Dispose(); _loading = null; }
        if (Game is not { } game) { IsLoading = false; return; }
        var cancel = _loading = new CancellationTokenSource();
        var token = cancel.Token;
        var keepSelected = refresh ? Selected?.Server.Id : null;
        if (!refresh)
        {
            StopRetrying();
            IsLoading = true;
            _all.Clear();
            Servers.Clear();
            Selected = null;
        }
        Error = null;
        try
        {
            var result = await _cache.GetAsync(game.Id, refresh);
            if (token.IsCancellationRequested) return;
            var favorites = ServerBookmarks.Favorites.Where(f => f.Game == game.Id).Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var recent = ServerBookmarks.Recent.Where(f => f.Game == game.Id).Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pings = _all.Where(s => s.Server.Ping is not null).GroupBy(s => s.Server.Ip).ToDictionary(g => g.Key, g => g.First().Server.Ping);
            _all.Clear();
            foreach (var s in ServerBrowser.Sort(result.Servers, ServerSort.Players))
                _all.Add(new ServerItemViewModel(s with { Friends = _cache.FriendsOn(s), Ping = s.Ping ?? pings.GetValueOrDefault(s.Ip) },
                    favorites.Contains(s.Id), recent.Contains(s.Id)));
            if (result.Servers.Count == 0 && result.Problems.Count > 0)
            {
                Error = string.Join(" ", result.Problems);
                ScheduleRetry();
            }
            else if (result.Problems.Count > 0 && result.KeptFrom is { } from)
            {
                KeptNote = $"Couldn't refresh: showing the list from {(from.Date == DateTime.Today ? from.ToString("HH:mm", System.Globalization.CultureInfo.CurrentCulture) : from.ToString("MMM d, HH:mm", System.Globalization.CultureInfo.CurrentCulture))}.";
                ScheduleRetry();
            }
            else { StopRetrying(); KeptNote = null; }
            MarkCurrent();
            Filters.ShowServers(_all.Select(s => s.Server).ToList());
            Refilter();
            _join.QueueCountChanged();
            if (_showId is { } show) { keepSelected = show; _showId = null; }
            Selected = (keepSelected is null ? null : Servers.FirstOrDefault(s => string.Equals(s.Server.Id, keepSelected, StringComparison.OrdinalIgnoreCase)))
                       ?? Servers.FirstOrDefault(s => s.HasFriends) ?? Servers.FirstOrDefault(s => s.IsFavorite) ?? Servers.FirstOrDefault();
            UiTask.Run(AddPingAsync(game.Id, token));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException)
        {
            if (token.IsCancellationRequested) return;
            if (_all.Count == 0) Error = $"Couldn't load servers: {ex.Message}";
            ScheduleRetry();
        }
        finally
        {
            if (_loading == cancel) IsLoading = false;
        }
    }

    private Avalonia.Threading.DispatcherTimer? _autoRefresh;

    private string? _keptNote;

    public string? KeptNote { get => _keptNote; private set { if (Set(ref _keptNote, value)) OnPropertyChanged(nameof(HasKeptNote)); } }
    public bool HasKeptNote => KeptNote is not null;

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(10);
    private const int MaxRetries = 3;
    private readonly Avalonia.Threading.DispatcherTimer _retry;
    private int _retries;

    private bool IsVisible => _autoRefresh?.IsEnabled == true;

    private bool NeedsRetry => (HasError || HasKeptNote) && !IsLoading;

    private void ScheduleRetry()
    {
        _retry.Stop();
        if (_retries >= MaxRetries) return;
        _retry.Interval = FirstRetry * (1 << _retries);
        _retries++;
        if (IsVisible) _retry.Start();
    }

    private void StopRetrying()
    {
        _retry.Stop();
        _retries = 0;
    }

    private void Retry()
    {
        _retry.Stop();
        if (NeedsRetry && IsVisible) UiTask.Run(LoadAsync(refresh: true));
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (!e.IsAvailable) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!NeedsRetry || !IsVisible) return;
            StopRetrying();
            UiTask.Run(LoadAsync(refresh: true));
        });
    }

    public void SetVisible(bool visible)
    {
        if (!visible) { _autoRefresh?.Stop(); _retry.Stop(); return; }
        if (_autoRefresh is null)
        {
            _autoRefresh = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _autoRefresh.Tick += (_, _) => { if (!IsLoading) UiTask.Run(LoadAsync(refresh: true)); };
        }
        _autoRefresh.Start();
        if (NeedsRetry && _retries > 0 && _retries <= MaxRetries) _retry.Start();
    }

    private async Task AddPingAsync(string game, CancellationToken cancel)
    {
        try
        {
            var pinged = await _cache.GetPingedAsync(game);
            if (cancel.IsCancellationRequested) return;
            var byAddress = pinged.Servers.GroupBy(s => s.Address).ToDictionary(g => g.Key, g => g.First().Ping);
            foreach (var item in _all)
                if (byAddress.TryGetValue(item.Server.Address, out var ping)) item.Update(item.Server with { Ping = ping });
            if (Filters.Filter.MaxPing is not null) Refilter();
            OnPropertyChanged(nameof(Tags));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException) { }
    }

    private void Refilter()
    {
        var text = Search.Trim();
        Servers.Clear();
        foreach (var s in _all)
        {
            s.MatchedPlayer = null;
            var inChip = Chip switch
            {
                ServerChip.Favorites => s.IsFavorite,
                ServerChip.Recent => s.IsRecent,
                ServerChip.Friends => s.HasFriends,
                _ => true,
            };
            if (!inChip || !Filters.Matches(s.Server)) continue;
            if (text.Length > 0 && !s.Name.Contains(text, StringComparison.OrdinalIgnoreCase) && !s.Detail.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                var player = text.Length < 2 ? null : s.Server.PlayerList.FirstOrDefault(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
                if (player is null) continue;
                s.MatchedPlayer = player.Name;
            }
            Servers.Add(s);
        }
        foreach (var n in new[] { nameof(AllCount), nameof(FavoritesCount), nameof(RecentCount), nameof(FriendsCount), nameof(IsEmpty) })
            OnPropertyChanged(n);
        Filters.ShowCounts(Servers.Count, _all.Count);
    }

    public ServerFilterViewModel Filters { get; }

    public Command ToggleFiltersCommand { get; }

    private bool _filterPanelOpen;

    public bool IsFilterPanelOpen
    {
        get => _filterPanelOpen;
        set
        {
            if (!Set(ref _filterPanelOpen, value)) return;
            OnPropertyChanged(nameof(ShowsDetails));
            if (value) Filters.CheckOwnedPacks();
        }
    }

    public bool ShowsDetails => HasSelected && !IsFilterPanelOpen;

    public void ShowDetailsOf(ServerItemViewModel item)
    {
        IsFilterPanelOpen = false;
        Selected = item;
    }

    public ServerItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            var refreshed = _selected is { } before && value is { } after && before.Server.Game == after.Server.Game &&
                            string.Equals(before.Server.Id, after.Server.Id, StringComparison.OrdinalIgnoreCase);
            if (_selected is not null) _selected.IsSelected = false;
            _selected = value;
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelected));
            OnPropertyChanged(nameof(ShowsDetails));
            OnPropertyChanged(nameof(SelectedIsCurrent));
            OnPropertyChanged(nameof(JoinTip));
            OnPropertyChanged(nameof(FavoriteText));
            OnPropertyChanged(nameof(HasBattlelog));
            OnPropertyChanged(nameof(CanSpectate));
            { OnPropertyChanged(nameof(JoinText)); OnPropertyChanged(nameof(IsLeaveQueue)); }
            OnPropertyChanged(nameof(CanJoin));
            UiTask.Run(LoadMapArtAsync());
            if (value is null) Details = null;
            else if (refreshed && Details is { } shown)
            {
                Details = ServerListCache.HasPlayersInList(value.Server)
                    ? shown with { Server = value.Server, Players = ServerListCache.Details(value.Server).Players }
                    : shown with { Server = value.Server };
                if (ServerListCache.HasPlayersInList(value.Server)) UiTask.Run(LoadRosterAsync(value.Server));
                if (HasBattlelogPage(value.Server) || !ServerListCache.HasPlayersInList(value.Server))
                    UiTask.Run(LoadDetailsAsync(value, playersShown: true, quiet: true));
            }
            else if (ServerListCache.HasPlayersInList(value.Server))
            {
                Details = ServerListCache.Details(value.Server);
                UiTask.Run(LoadRosterAsync(value.Server));
                if (HasBattlelogPage(value.Server)) UiTask.Run(LoadDetailsAsync(value, playersShown: true));
            }
            else { Details = null; UiTask.Run(LoadDetailsAsync(value, playersShown: false)); }
        }
    }

    public bool HasSelected => Selected is not null;

    private readonly MapArtStore _mapArt;
    private Avalonia.Media.Imaging.Bitmap? _mapPicture;
    private string? _mapPictureFor;

    public Avalonia.Media.Imaging.Bitmap? MapPicture { get => _mapPicture; private set => Set(ref _mapPicture, value); }

    private async Task LoadMapArtAsync()
    {
        var server = Selected?.Server;
        var key = server is null ? null : server.Game + "/" + server.Map;
        if (key == _mapPictureFor) return;
        _mapPictureFor = key;
        if (server is null) { MapPicture = null; return; }
        var picture = await _mapArt.GetAsync(server.Game, server.Map);
        if (_mapPictureFor == key) MapPicture = picture;
    }

    public ServerDetails? Details
    {
        get => _details;
        private set
        {
            Set(ref _details, value);
            BuildRotation();
            MarkCurrent();
            foreach (var n in new[] { nameof(Teams), nameof(Tags), nameof(Description), nameof(HasDescription), nameof(Message), nameof(HasMessage),
                         nameof(Rotation), nameof(HasRotation), nameof(Rules), nameof(HasRules), nameof(FriendsHere), nameof(HasFriendsHere), nameof(HasPlayers), nameof(PlayersProblem), nameof(HasPlayersProblem), nameof(UnteamedPlayers), nameof(HasUnteamedPlayers), nameof(UnteamedTitle), nameof(UnteamedNote), nameof(UnteamedCount) })
                OnPropertyChanged(n);
        }
    }


    public IReadOnlyList<TeamView> Teams
    {
        get
        {
            if (Details is not { } d || Selected is not { } sel) return Array.Empty<TeamView>();
            var friends = sel.Server.Friends.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return d.Players.Where(p => p.Team > 0).GroupBy(p => p.Team).OrderBy(g => g.Key)
                .Select(g => new TeamView($"Team {g.Key}", g.OrderByDescending(p => p.Score).ThenByDescending(p => p.Rank)
                    .Select((p, i) => Row(sel.Server, p, i + 1, friends)).ToList(), d.Server.TicketsOf(g.Key))).ToList();
        }
    }

    public bool HasPlayers => Teams.Count > 0;

    public string? PlayersProblem => Details?.PlayersProblem;
    public bool HasPlayersProblem => PlayersProblem is not null && !IsLoadingDetails;

    public IReadOnlyList<string> Tags
    {
        get
        {
            if (Selected?.Server is not { } s) return Array.Empty<string>();
            var tags = new List<string>();
            if (s.Region is { Length: > 0 } r) tags.Add(RegionLabel(r));
            if (s.Ranked == true) tags.Add("Ranked");
            if (s.PunkBuster == true) tags.Add("PunkBuster");
            if (s.Password) tags.Add("Password");
            if (s.Ping is { } p) tags.Add($"{p} ms");
            var rules = Details?.Rules;
            if ((rules?.Preset ?? s.Preset) is { } preset) tags.Insert(0, preset);
            if ((rules?.TickRate ?? s.TickRate) is { } hz) tags.Add($"{hz} Hz");
            if (rules?.FairFight ?? s.FairFight == true) tags.Add("FairFight");
            if (s.Commanders is { } cmd) tags.Add($"Commanders {cmd.Current}/{cmd.Max}");
            if (s.Reserved is { } reserved) tags.Add(reserved == 1 ? "1 slot reserved" : $"{reserved} slots reserved");
            if (s.Players >= s.MaxPlayers)
                tags.Insert(0, s.QueueSlots is { } size ? $"Full · {s.Queue}/{size} in queue" : s.Queue > 0 ? $"Full · {s.Queue} in queue" : "Full");
            return tags;
        }
    }

    internal static string RegionLabel(string region) => ServerBrowser.RegionLabel(region);

    public string? Description => Details?.Description;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public string? Message => Details?.Message is { Length: > 0 } m && !string.Equals(m.Trim(), Description?.Trim(), StringComparison.Ordinal)
        && Description?.Contains(m.Trim(), StringComparison.Ordinal) != true ? m : null;
    public bool HasMessage => Message is not null;

    public IReadOnlyList<RotationTileViewModel> Rotation { get; private set; } = Array.Empty<RotationTileViewModel>();
    public bool HasRotation => Rotation.Count > 0;

    private ServerDetails? _rotationFor;

    private void BuildRotation()
    {
        if (ReferenceEquals(_rotationFor, Details)) return;
        _rotationFor = Details;
        if (Details is not { } d || Selected?.Server is not { } server) { Rotation = Array.Empty<RotationTileViewModel>(); return; }
        Rotation = d.RotationEntries.Select(e => new RotationTileViewModel(e)).ToList();
        foreach (var (tile, entry) in Rotation.Zip(d.RotationEntries))
            UiTask.Run(LoadRotationPictureAsync(tile, server.Game, entry.MapCode));
    }

    private async Task LoadRotationPictureAsync(RotationTileViewModel tile, string game, string map) =>
        tile.Picture = await _mapArt.GetAsync(game, map);

    public IReadOnlyList<ServerRule> Rules => Details?.Rules?.Settings ?? (IReadOnlyList<ServerRule>)Array.Empty<ServerRule>();
    public bool HasRules => Rules.Count > 0;
    public string FriendsHere => Selected?.Server.Friends is { Count: > 0 } f ? $"{string.Join(", ", f)} {(f.Count == 1 ? "is" : "are")} playing here" : "";
    public bool HasFriendsHere => FriendsHere.Length > 0;
    public string FavoriteText => Selected?.IsFavorite == true ? "Unfavorite" : "Favorite";
    public bool HasBattlelog => Selected?.Server is { } s && HasBattlelogPage(s);

    public string JoinText => Selected?.Server is not { } s ? "Join"
        : !SelectedJoinable ? ServerBrowser.IsGatewayGame(s.Game) ? "Join in the Battlefield launcher" : "Can't join"
        : JoiningSelected && _join.IsQueued ? _join.Position is { } p ? $"Leave queue · position {p}" : "Leave queue"
        : JoiningSelected ? "Joining ..."
        : s.Players < s.MaxPlayers ? "Join"
        : QueueIsFull ? "Queue full"
        : $"Join queue · spot {s.Queue + 1}";

    public bool IsLeaveQueue => JoiningSelected && _join.IsQueued;

    private bool JoiningSelected => _join.IsJoining && Selected?.Server is { } s && string.Equals(_join.ServerGuid, s.Id, StringComparison.OrdinalIgnoreCase);

    public bool QueueIsFull => Selected?.Server is { QueueSlots: { } size } s && s.Players >= s.MaxPlayers && s.Queue >= size;
    public bool CanJoin => JoiningSelected ? _join.IsQueued : SelectedJoinable && !QueueIsFull && !SelectedIsCurrent;

    public bool CanSpectate => SelectedJoinable && Selected?.Server is { } s && (s.SpectatorSlots is > 0 || s.PlayerList.Any(p => p.Type == 1));

    public Command JoinCommand { get; }
    public Command SpectateCommand { get; }
    public Command FavoriteCommand { get; }
    public Command BattlelogCommand { get; }

    private readonly PlayerRequests _requests;

    private AvatarView AvatarOf(GameServer server, ServerPlayer p) =>
        _requests.AvatarFor(server.Game, p.Name, p.AccountName, p.GravatarMd5,
            server.Game is "bf3" or "bf4" or "bfh" ? () => GravatarOfAsync(server, p) : null);

    private async Task<string?> GravatarOfAsync(GameServer server, ServerPlayer player)
    {
        if ((await _cache.GetRosterAsync(server)).Find(player) is { } listed) return listed.GravatarMd5;
        return await _browser.PlayerGravatarAsync(server.Game, player.Name);
    }

    private static bool HasBattlelogPage(GameServer server) => server.Game is "bf3" or "bf4" or "bfh" && server.Guid is not null;

    private async Task LoadDetailsAsync(ServerItemViewModel item, bool playersShown, bool quiet = false)
    {
        LoadingText = quiet ? null
            : ServerBrowser.IsGatewayGame(item.Server.Game) ? "Loading the description and rules from EA ..."
            : !HasBattlelogPage(item.Server) ? null
            : playersShown ? "Loading the description and rules from Battlelog ..."
            : "Loading the description, rules and players from Battlelog ...";
        try
        {
            var details = await _cache.GetBattlelogDetailsAsync(item.Server, _all.Select(s => s.Server).ToList());
            if (Selected != item) return;
            Details = details.Players.Count == 0 && Details is { Players.Count: > 0 } shown ? details with { Players = shown.Players } : details;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException) { }
        finally { if (Selected == item) LoadingText = null; }
    }

    private PlayerIndex? _roster;
    private string? _rosterFor;

    private async Task LoadRosterAsync(GameServer server)
    {
        if (server.Game is not ("bf3" or "bf4" or "bfh")) return;
        if (_rosterFor != server.Id) { _roster = null; _rosterFor = server.Id; }
        var roster = await _cache.GetRosterAsync(server);
        if (_rosterFor != server.Id || roster.Count == 0) return;
        _roster = roster;
        OnPropertyChanged(nameof(Teams));
        OnPropertyChanged(nameof(UnteamedPlayers));
    }

    private ServerPlayer WithRoster(GameServer server, ServerPlayer p) =>
        _rosterFor == server.Id && _roster?.Find(p) is { } more
            ? p with { PersonaId = p.PersonaId ?? more.PersonaId, ClanTag = p.ClanTag ?? more.ClanTag, AccountName = p.AccountName ?? more.AccountName, GravatarMd5 = p.GravatarMd5 ?? more.GravatarMd5 }
            : p;

    private string? _loadingText;

    public string? LoadingText { get => _loadingText; private set { if (Set(ref _loadingText, value)) { OnPropertyChanged(nameof(IsLoadingDetails)); OnPropertyChanged(nameof(HasPlayersProblem)); } } }
    public bool IsLoadingDetails => LoadingText is not null;

    public IReadOnlyList<PlayerRow> UnteamedPlayers
    {
        get
        {
            if (Details is not { } d || Selected is not { } sel) return Array.Empty<PlayerRow>();
            var friends = sel.Server.Friends.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return d.Players.Where(p => p.Team <= 0).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select((p, i) => Row(sel.Server, p, i + 1, friends) with { Unteamed = true }).ToList();
        }
    }

    public string UnteamedCount => UnteamedPlayers.Count == 1 ? "1 player" : $"{UnteamedPlayers.Count} players";

    private PlayerRow Row(GameServer server, ServerPlayer player, int place, HashSet<string> friends) => RowOf(server, WithRoster(server, player), place, friends);

    private PlayerRow RowOf(GameServer server, ServerPlayer p, int place, HashSet<string> friends) =>
        new(place, p.Name, p.Squad ?? "", p.Score, p.Kills, p.Deaths, p.Ping is { } ping ? $"{ping}" : "–", friends.Contains(p.Name),
            new Command(() => OpenUrl(ServerBrowser.ProfileUrl(server.Game, p.Name))),
            new Command(() => UiTask.Run(JoinPlayerAsync(server, p.Name, p.PersonaId))),
            ServerBrowser.ProfileUrl(server.Game, p.Name) is not null)
        {
            AddFriend = new Command(() => UiTask.Run(_requests.AddFriendAsync(p.AccountName ?? p.Name))),
            Message = new Command(() => UiTask.Run(_requests.OpenChatAsync(p.AccountName ?? p.Name, AvatarOf(server, p)))),
            OpenEaProfile = new Command(() => _requests.OpenPlayer(p.AccountName ?? p.Name)),
            CopyName = new Command(() => UiTask.Run(_ui.CopyAsync(p.Name))),
            Block = new Command(() => UiTask.Run(_blocking.BlockAsync(p.AccountName ?? p.Name))),
            ClanTag = p.ClanTag,
            AccountName = p.AccountName,
            IsPending = _requests.IsPending(p.Name, p.AccountName),
            WithdrawRequest = new Command(() => UiTask.Run(_requests.WithdrawAsync(_requests.PendingName(p.Name, p.AccountName)))),
            Avatar = AvatarOf(server, p),
            IsYou = IsYou(p),
            IsYourAccount = !IsYou(p) && IsYourOtherAccount(p),
            RankIcon = ServerListCache.HasPlayersInList(server) ? _ranks.Get(server.Game, p.Rank) : null,
            HasScores = !ServerBrowser.IsGatewayGame(server.Game),
            HasRanks = server.Game != "bfv",
            Joinable = ServerBrowser.CanJoin(server),
            Rank = p.Rank,
            Premium = p.Premium,
            State = p.State,
            OnServer = p.JoinedAt is { } joined && DateTimeOffset.UtcNow - joined is { } on && on >= TimeSpan.Zero ? on : null,
        };

    private readonly SnowSession _session;
    private readonly MapDlcCheck _mapCheck;
    private readonly ServerPasswords _passwords;
    private readonly PlayerBlocking _blocking;
    private readonly RankIconStore _ranks;
    private Task<(string? PersonaId, string? PersonaName)>? _you;

    private bool IsYou(ServerPlayer p) => IsYou(p.Name, p.PersonaId);

    private bool IsYou(string playerName, string? personaId)
    {
        _you ??= LoadYouAsync();
        if (!_you.IsCompletedSuccessfully) return false;
        var (id, name) = _you.Result;
        return (id is { Length: > 0 } && personaId == id)
               || (name is { Length: > 0 } && string.Equals(playerName, name, StringComparison.OrdinalIgnoreCase));
    }

    private Task<(HashSet<string> Ids, HashSet<string> Names)>? _otherAccounts;

    private bool IsYourOtherAccount(ServerPlayer p)
    {
        _otherAccounts ??= LoadOtherAccountsAsync();
        if (!_otherAccounts.IsCompletedSuccessfully) return false;
        var (ids, names) = _otherAccounts.Result;
        return (p.PersonaId is { Length: > 0 } id && ids.Contains(id)) || names.Contains(p.Name);
    }

    private async Task<(HashSet<string>, HashSet<string>)> LoadOtherAccountsAsync()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var summary in await _session.Store.ListAsync(CancellationToken.None))
        {
            if (summary.IsActive) continue;
            try
            {
                if (await _session.Store.LoadAsync(summary.Id, CancellationToken.None) is not { } account) continue;
                if (account.PersonaId is { Length: > 0 } id) ids.Add(id);
                if (account.DisplayName is { Length: > 0 } name) names.Add(name);
            }
            catch (IOException) { }
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { OnPropertyChanged(nameof(Teams)); OnPropertyChanged(nameof(UnteamedPlayers)); });
        return (ids, names);
    }

    public void AccountChanged()
    {
        _you = null;
        _otherAccounts = null;
        OnPropertyChanged(nameof(Teams));
        OnPropertyChanged(nameof(UnteamedPlayers));
        MarkCurrent();
    }

    private async Task<(string?, string?)> LoadYouAsync()
    {
        try
        {
            var token = await _session.GetAccessTokenAsync();
            if (token is null) return (null, null);
            var you = await Snow.Core.Battlelog.BattlelogSession.GetPersonaAsync(token, CancellationToken.None);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { OnPropertyChanged(nameof(Teams)); OnPropertyChanged(nameof(UnteamedPlayers)); MarkCurrent(); });
            return you;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException) { return (null, null); }
    }
    public bool HasUnteamedPlayers => UnteamedPlayers.Count > 0;

    public string UnteamedTitle => TeamsUnknown ? "Players"
        : UnteamedPlayers.Count > 0 && UnteamedPlayers.All(p => p.State == PlayerState.Spectating) ? "Spectators" : "Not on a team";
    public string UnteamedNote => string.Join(" · ", new[] { TeamsUnknown ? "Teams and scores aren't known for this server" : "", StateCounts(UnteamedPlayers.Select(p => p.State)) }
        .Where(part => part.Length > 0));
    private bool TeamsUnknown => UnteamedPlayers.Any(p => p.State == PlayerState.TeamUnknown);

    internal static string StateCounts(IEnumerable<PlayerState> states) => string.Join(" · ", states.GroupBy(s => s).OrderBy(g => g.Key)
        .Where(g => PlayerRow.StateLabel(g.Key).Length > 0).Select(g => CountOf(g.Key, g.Count())));

    private static string CountOf(PlayerState state, int count) => (state, count) switch
    {
        (PlayerState.Reserved, not 1) => $"{count} slots reserved",
        (PlayerState.Commander, not 1) => $"{count} commanders",
        _ => $"{count} {PlayerRow.StateLabel(state).ToLowerInvariant()}",
    };

    private async Task JoinAsync(bool spectate)
    {
        if (Selected?.Server is not { } s) return;
        if (JoiningSelected && _join.IsQueued && !spectate) { _join.CancelCommand.Execute(null); return; }
        if (!await _mapCheck.ConfirmAsync(s.Game, s.Id, s.Map, s.MapLabel)) return;
        var (go, password) = await _passwords.AskAsync(s.Game, s.Id, s.DisplayName, s.Password);
        if (!go) return;
        await _join.RunAsync(spectate ? "Getting ready to spectate" : "Getting ready to join", s.DisplayName, waiting: () => WaitingOn(s.Id), join: async (say, ct) =>
        {
            var profile = s.Game == "vu" ? null : await _resolver.ResolveAsync(s.Game, null, ct);
            return await _host.JoinAsync(profile, s.Game, s.Id, spectate: spectate, cancellationToken: ct, reporter: say, password: password);
        }, window: s.Game != "vu");
    }

    private int? WaitingOn(string guid) =>
        _all.FirstOrDefault(i => string.Equals(i.Server.Id, guid, StringComparison.OrdinalIgnoreCase))?.Server.Queue;

    private void ToggleFavorite()
    {
        if (Selected is not { } sel) return;
        if (sel.IsFavorite) ServerBookmarks.RemoveFavorite(sel.Server.Game, sel.Server.Id);
        else ServerBookmarks.AddFavorite(sel.Server.Game, sel.Server.Id, sel.Name);
        sel.IsFavorite = !sel.IsFavorite;
        OnPropertyChanged(nameof(FavoriteText));
        OnPropertyChanged(nameof(FavoritesCount));
    }

    public void Dispose()
    {
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        _retry.Stop();
        _autoRefresh?.Stop();
        Filters.Dispose();
        _loading?.Dispose();
    }

    private void OpenBattlelog()
    {
        if (Selected?.Server is not { Game: "bf3" or "bf4" or "bfh", Guid: not null } s) return;
        OpenUrl($"https://battlelog.battlefield.com/{s.Game}/servers/show/pc/{s.Guid}/");
    }

    private static void OpenUrl(string? url) => Links.Open(url);

    private async Task JoinPlayerAsync(GameServer server, string name, string? knownPersonaId = null)
    {
        if (!await _mapCheck.ConfirmAsync(server.Game, server.Id, server.Map, server.MapLabel)) return;
        var (go, password) = await _passwords.AskAsync(server.Game, server.Id, server.DisplayName, server.Password);
        if (!go) return;
        if (server.Game == "vu")
        {
            await _join.RunAsync($"Joining {name}'s server", server.DisplayName, (say, ct) => _host.JoinAsync(null, "vu", server.Id, cancellationToken: ct, reporter: say, password: password),
                window: false);
            return;
        }
        await _join.RunAsync(knownPersonaId is { Length: > 0 } ? $"Joining {name}'s squad" : $"Finding {name} on Battlelog", server.DisplayName, waiting: () => WaitingOn(server.Id), join: async (say, ct) =>
        {
            var profile = await _resolver.ResolveAsync(server.Game, null, ct);
            var personaId = knownPersonaId is { Length: > 0 } ? knownPersonaId : await RosterPersonaAsync(server, name);
            if (personaId is { Length: > 0 })
            {
                _join.Step($"Joining {name}'s squad", "Anywhere on the server if their squad is full.");
                return await _host.JoinAsync(profile, server.Game, server.Id, personaId, cancellationToken: ct, reporter: say, password: password);
            }
            var found = await FindPlayerAsync(server.Game, name, ct);
            _join.Step(found is { PersonaId.Length: > 0 } ? $"Joining {name}'s squad" : $"Joining {name}'s server",
                found is { PersonaId.Length: > 0 } ? "Anywhere on the server if their squad is full." : "Battlelog doesn't show their squad right now.");
            var samePlace = found is null || string.Equals(found.Guid, server.Id, StringComparison.OrdinalIgnoreCase);
            return await _host.JoinAsync(profile, server.Game, found?.Guid ?? server.Id, found?.PersonaId, cancellationToken: ct, reporter: say,
                password: samePlace ? password : null);
        });
    }

    private static readonly TimeSpan[] FindPlayerBackoff = [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    private async Task<string?> RosterPersonaAsync(GameServer server, string name) =>
        server.Game is "bf3" or "bf4" or "bfh" && (await _cache.GetRosterAsync(server)).Find(name) is { PersonaId: { Length: > 0 } id } ? id : null;

    private async Task<Snow.Core.Battlelog.BattlelogPresence.PlayingServer?> FindPlayerAsync(string game, string name, CancellationToken ct)
    {
        var found = await _browser.FindPlayerAsync(game, name, ct);
        foreach (var wait in FindPlayerBackoff)
        {
            if (found is not null) break;
            await Task.Delay(wait, ct);
            found = await _browser.FindPlayerAsync(game, name, ct);
        }
        return found;
    }
}
