using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class ServersViewModel : ObservableObject, IDisposable
{
    private static readonly Dictionary<string, (string Short, string Full)> Names = new()
    {
        ["bf3"] = ("BF3", "Battlefield 3"), ["bf4"] = ("BF4", "Battlefield 4"), ["bfh"] = ("BFH", "Battlefield Hardline"),
        ["bf1"] = ("BF1", "Battlefield 1"), ["bfv"] = ("BFV", "Battlefield V"), ["vu"] = ("VU", "Venice Unleashed"),
    };

    private readonly ServerListCache _cache;
    private readonly ServerBrowser _browser;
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
    private readonly SnowSession _session;
    private readonly MapDlcCheck _mapCheck;
    private readonly ServerPasswords _passwords;
    private readonly PlayerBlocking _blocking;
    private readonly RankIconStore _ranks;

    public ServersViewModel(ServerListCache cache, ServerBrowser browser, AppUi ui,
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
        foreach (var g in games) Games.Add(new ServerGameChoice(g, Names[g].Short, Names[g].Full, c => Game = c));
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
            foreach (var n in new[] { nameof(CanSearchPlayers), nameof(SearchPlayers), nameof(SearchServers), nameof(SearchHint) }) OnPropertyChanged(n);
            if (value is not null) Filters.ShowGame(value.Id);
            UiTask.Run(LoadAsync());
        }
    }

    public ObservableCollection<ServerItemViewModel> Servers { get; } = new();

    public string Search
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value)) return;
            Refilter();
            OpenTheOnlyMatch();
        }
    }

    private void OpenTheOnlyMatch()
    {
        if (SearchPlayers && Search.Trim().Length > 0 && Servers.Count == 1 && !ReferenceEquals(Selected, Servers[0])) ShowDetailsOf(Servers[0]);
    }

    private bool IsSearchedPlayer(string name) =>
        SearchPlayers && Search.Trim() is { Length: > 0 } text && name.Contains(text, StringComparison.OrdinalIgnoreCase);

    private bool _searchPlayers;

    public bool SearchPlayers
    {
        get => _searchPlayers && CanSearchPlayers;
        set
        {
            if (!Set(ref _searchPlayers, value)) return;
            OnPropertyChanged(nameof(SearchServers));
            OnPropertyChanged(nameof(SearchHint));
            Refilter();
            OpenTheOnlyMatch();
        }
    }

    public bool SearchServers { get => !SearchPlayers; set => SearchPlayers = !value; }

    public bool CanSearchPlayers => Game is not { } game || !ServerBrowser.IsGatewayGame(game.Id);

    public string SearchHint => SearchPlayers ? "Player name" : "Server, map or mode";

    public string EmptyText => Search.Trim().Length > 0 && SearchPlayers ? "No server lists a player with that name." : "No servers here.";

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
        : !SelectedJoinable && Selected?.Server is { } s ? $"Snow can't join this server: {ServerBrowser.CantJoin(s)}"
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
        foreach (var s in _all) s.IgnoresBots = Filters.IgnoresBots;
        foreach (var s in ServerBrowser.Sort(_all, i => i.Shown, Filters.Filter.Sort))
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
            if (text.Length > 0 && SearchPlayers)
            {
                if (s.Shown.PlayerList.FirstOrDefault(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) is not { } player) continue;
                s.MatchedPlayer = player.Name;
            }
            else if (text.Length > 0 && !s.Name.Contains(text, StringComparison.OrdinalIgnoreCase) && !s.Detail.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
            Servers.Add(s);
        }
        foreach (var n in new[] { nameof(AllCount), nameof(FavoritesCount), nameof(RecentCount), nameof(FriendsCount), nameof(IsEmpty), nameof(EmptyText) })
            OnPropertyChanged(n);
        Filters.ShowCounts(Servers.Count, _all.Count);
        OnPropertyChanged(nameof(Teams));
        OnPropertyChanged(nameof(UnteamedPlayers));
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

    public void Dispose()
    {
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        _retry.Stop();
        _autoRefresh?.Stop();
        Filters.Dispose();
        _loading?.Dispose();
    }
}
