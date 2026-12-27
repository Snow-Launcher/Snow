using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class ServersViewModel
{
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
            LoadingText = null;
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
            foreach (var n in new[] { nameof(Teams), nameof(TeamsHavePing), nameof(Tags), nameof(Description), nameof(HasDescription), nameof(Message), nameof(HasMessage),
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
                .Select(g => new TeamView($"Team {g.Key}", g.OrderBy(p => p.Bot).ThenByDescending(p => p.Score).ThenByDescending(p => p.Rank)
                    .Select((p, i) => Row(sel.Server, p, i + 1, friends)).ToList(), d.Server.TicketsOf(g.Key))).ToList();
        }
    }

    public bool HasPlayers => Teams.Count > 0;

    public bool TeamsHavePing => Details?.Players.Any(p => p.Team > 0 && (p.Bot || p.Ping is not null)) == true;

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
            if (s.BotsText is { } bots) tags.Add(bots);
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

    public IReadOnlyList<ServerRule> Rules => Details?.Rules?.Settings ?? Array.Empty<ServerRule>();
    public bool HasRules => Rules.Count > 0;
    public string FriendsHere => Selected?.Server.Friends is { Count: > 0 } f ? $"{string.Join(", ", f)} {(f.Count == 1 ? "is" : "are")} playing here" : "";
    public bool HasFriendsHere => FriendsHere.Length > 0;
    public string FavoriteText => Selected?.IsFavorite == true ? "Unfavorite" : "Favorite";
    public bool HasBattlelog => Selected?.Server is { } s && HasBattlelogPage(s);

    public string JoinText => Selected?.Server is not { } s ? "Join"
        : !SelectedJoinable ? "Can't join"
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
            ServerBrowser.HasBattlelogPage(server.Game) ? () => GravatarOfAsync(server, p) : null);

    private async Task<string?> GravatarOfAsync(GameServer server, ServerPlayer player)
    {
        if ((await _cache.GetRosterAsync(server)).Find(player) is { } listed) return listed.GravatarMd5;
        return await _browser.PlayerGravatarAsync(server.Game, player.Name);
    }

    private static bool HasBattlelogPage(GameServer server) => ServerBrowser.HasBattlelogPage(server.Game) && server.Guid is not null;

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
        if (!ServerBrowser.HasBattlelogPage(server.Game)) return;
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
        new(place, p.Name, p.Squad ?? "", p.Score, p.Kills, p.Deaths, p.Bot ? "Bot" : p.Ping is { } ping ? $"{ping}" : "–", friends.Contains(p.Name),
            new Command(() => OpenUrl(ServerBrowser.ProfileUrl(server.Game, p.Name))),
            new Command(() => UiTask.Run(JoinPlayerAsync(server, p.Name, p.PersonaId))),
            ServerBrowser.ProfileUrl(server.Game, p.Name) is not null)
        {
            IsBot = p.Bot,
            IsSearched = IsSearchedPlayer(p.Name),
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
}
