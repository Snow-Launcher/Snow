using System.Collections.ObjectModel;
using Snow.App;
using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record FriendRow(EaPlayer Player, string Status, bool InGame, bool Online, bool CanJoin, Command Join)
{
    public string? ServerDetail { get; init; }
    public bool HasServerDetail => ServerDetail is not null;

    public AvatarView? Avatar { get; init; }

    public bool IsFriend { get; init; } = true;
    public Command? Close { get; init; }
    public Command? Add { get; init; }
    public bool CanAdd { get; init; }
    public string AddText { get; init; } = "";
    public bool IsFavorite { get; init; }
    public string FavoriteText => IsFavorite ? "Remove from favorites" : "Add to favorites";
    public Command? ToggleFavorite { get; init; }
    public Command? Message { get; init; }
    public bool CanMessage => Message is not null;
    public Command? Open => Message ?? OpenEaProfile;
    public int Unread { get; init; }
    public bool HasUnread => Unread > 0;
    public Command? Remove { get; init; }

    public Command? Block { get; init; }
    public Command? OpenProfile { get; init; }
    public Command? OpenEaProfile { get; init; }
    public Command? CopyName { get; init; }
    private static readonly string[] Colors = { "#3A5A86", "#7A4E2E", "#4E6B3A", "#6B3A6B", "#2E6B6B", "#86503A" };

    public string Name => Player.DisplayName;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public string Color => Colors[(int)((uint)Player.Pd.Aggregate(17, (h, c) => h * 31 + c) % Colors.Length)];
    public bool Offline => !Online;
    public bool IsAway { get; init; }

    public bool LooksLike(FriendRow other) =>
        Player == other.Player && Status == other.Status && InGame == other.InGame && Online == other.Online && CanJoin == other.CanJoin && IsAway == other.IsAway
        && ServerDetail == other.ServerDetail && IsFavorite == other.IsFavorite && Unread == other.Unread && CanMessage == other.CanMessage && Avatar == other.Avatar && IsFriend == other.IsFriend && CanAdd == other.CanAdd && AddText == other.AddText;
}

public sealed record BlockedRow(EaPlayer Player, Command Unblock)
{
    public string Name => Player.DisplayName;
}

public sealed record PlayerMenu(Command Message, Command OpenEaProfile, Command OpenProfile, Command CopyName, Command Block);

public sealed record SentRow(EaPlayer Player, Command Withdraw)
{
    public PlayerMenu? Menu { get; init; }
    public AvatarView? Avatar { get; init; }
    public string Name => Player.DisplayName;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed record RequestRow(EaPlayer Player, Command Accept, Command Decline)
{
    public PlayerMenu? Menu { get; init; }
    public AvatarView? Avatar { get; init; }
    public string Name => Player.DisplayName;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed record ResultRow(EaPlayer Player, string Relation, PlayerMenu Menu, Command Add)
{
    public AvatarView? Avatar { get; init; }
    public bool CanAdd { get; init; }
    public string AddTip { get; init; } = "";
    public string Name => Player.DisplayName;
    public bool HasRelation => Relation.Length > 0;
}

public sealed class FriendSection : ObservableObject
{
    private bool _isOpen;
    private int _count;

    public FriendSection(string title, ISettingsStore settings)
    {
        Title = title;
        _isOpen = !settings.Load().FoldedFriendSections.Contains(title);
        ToggleCommand = new Command(() =>
        {
            IsOpen = !IsOpen;
            settings.Update(s =>
            {
                var folded = s.FoldedFriendSections.Where(t => t != title).ToList();
                if (!IsOpen) folded.Add(title);
                return s with { FoldedFriendSections = folded };
            });
        });
    }

    public string Title { get; }
    public int Count { get => _count; set => Set(ref _count, value); }
    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }
    public Command ToggleCommand { get; }
}

public sealed record FriendGroup(FriendSection Section, IReadOnlyList<FriendRow> Friends);

public sealed class FriendsViewModel : ObservableObject
{
    private const int OfflineShown = 8;

    private readonly FriendsHub _hub;
    private readonly FriendLocator _locator;
    private readonly GameResolver _resolver;
    private readonly AppHost _host;
    private readonly GuiReporter _reporter;
    private FriendsOverview? _overview;
    private const int ShortestSearch = 3, ResultsShown = 20;
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(350);
    private string _searchText = "";
    private string? _foundFor, _searchError;
    private IReadOnlyList<EaPlayer> _found = [];
    private bool _isSearchRunning, _searchedExactly;
    private int _search;
    private bool _showAllOffline;
    private bool _isLoading;

    private readonly ServerListCache _servers;
    private readonly AvatarStore _avatars;
    private readonly Dictionary<string, AvatarView> _avatarViews = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string> _gravatars = new Dictionary<string, string>();
    private Task? _gravatarsLoading;

    private readonly ISettingsStore _settings;
    private readonly AppUi _ui;
    private readonly JoinStatusViewModel _join;
    private readonly AppNavigation _navigation;
    private readonly ServerBrowser _browser;
    private readonly Dictionary<string, AvatarView> _strangerAvatars = new(StringComparer.Ordinal);

    public FriendsViewModel(FriendsHub hub, FriendLocator locator, GameResolver resolver, AppHost host, GuiReporter reporter, ServerListCache servers, AvatarStore avatars,
        ISettingsStore settings, AppUi ui, JoinStatusViewModel join, MapDlcCheck mapCheck, ServerPasswords passwords, PlayerBlocking blocking, AppNavigation navigation, ServerBrowser browser)
    {
        _browser = browser;
        _navigation = navigation;
        _mapCheck = mapCheck;
        _passwords = passwords;
        _blocking = blocking;
        blocking.Changed += () => UiTask.Run(LoadAsync());
        _join = join;
        _settings = settings;
        _ui = ui;
        _servers = servers;
        _avatars = avatars;
        _hub = hub;
        _locator = locator;
        _resolver = resolver;
        _host = host;
        _reporter = reporter;
        SearchCommand = new Command(() => UiTask.Run(SearchAsync(now: true)));
        ClearSearchCommand = new Command(() => SearchText = "");
        ShowAllOfflineCommand = new Command(() => { _showAllOffline = true; Rebuild(); });
        host.Changed += () => { if (_overview is null) Freshen(); else Rebuild(); };
        host.ChatChanged += _ => { if (!CurrentUnread().SequenceEqual(_unread)) Rebuild(); };
    }

    public ObservableCollection<RequestRow> Requests { get; } = new();
    public bool HasRequests => Requests.Count > 0;

    public ObservableCollection<SentRow> Sent { get; } = new();
    public bool HasSent => Sent.Count > 0;

    public ObservableCollection<BlockedRow> Blocked { get; } = new();
    public bool HasBlocked => Blocked.Count > 0;
    public ObservableCollection<FriendGroup> Groups { get; } = new();

    private readonly Dictionary<string, FriendSection> _sections = new(StringComparer.Ordinal);
    public FriendSection RequestsSection => Section("Requests");
    public FriendSection SentSection => Section("Sent");
    public FriendSection BlockedSection => Section("Blocked");
    public FriendSection OfflineSection => Section("Offline");

    private FriendSection Section(string title) =>
        _sections.TryGetValue(title, out var known) ? known : _sections[title] = new FriendSection(title, _settings);

    private FriendGroup Group(string title, IReadOnlyList<FriendRow> friends, int total)
    {
        var section = Section(title);
        section.Count = total;
        return new FriendGroup(section, friends);
    }

    private IReadOnlyList<FriendRow> _rows = [];
    private List<(string Pd, int Unread)> _unread = [];

    private List<(string Pd, int Unread)> CurrentUnread() =>
        _host.Host?.Chat.Book.All.Where(c => c.Unread > 0 || IsOtherChat(c)).Select(c => (c.Pd, c.Unread)).OrderBy(c => c.Pd, StringComparer.Ordinal).ToList() ?? [];

    private bool IsOtherChat(ChatConversation c) =>
        c.HasMessages && _overview is { } o && o.Friends.All(f => f.Pd != c.Pd) && o.Blocked.All(b => b.Pd != c.Pd) && _host.Host?.Chat is { } chat && chat.Allows(c.Pd) && !chat.IsClosed(c.Pd);

    public event Action<string>? ChatClosed;

    private void CloseChat(string pd)
    {
        _host.Host?.Chat.CloseChat(pd);
        ChatClosed?.Invoke(pd);
        Rebuild();
    }

    public void ReopenChat(string pd)
    {
        if (_host.Host?.Chat is not { } chat || !chat.IsClosed(pd)) return;
        chat.ReopenChat(pd);
        Rebuild();
    }

    public AvatarView AvatarFor(string pd, string name) => RowFor(pd)?.Avatar ?? StrangerAvatar(pd, name);

    public void KeepAvatar(string pd, AvatarView avatar)
    {
        if (RowFor(pd)?.IsFriend == true || _strangerAvatars.GetValueOrDefault(pd) == avatar) return;
        _strangerAvatars[pd] = avatar;
        if (RowFor(pd) is not null) Rebuild();
    }

    private AvatarView StrangerAvatar(string pd, string name)
    {
        if (_strangerAvatars.TryGetValue(pd, out var known)) return known;
        var view = new AvatarView(_avatars, "chat-" + pd, name, null, null,
            async () => await _browser.PlayerGravatarAsync("bf4", name) ?? await _browser.PlayerGravatarAsync("bf3", name), () => EaPictureAsync(pd));
        _strangerAvatars[pd] = view;
        return view;
    }

    private async Task<string?> EaPictureAsync(string pd)
    {
        try { return (await Task.Run(() => _hub.FindPlayerAsync(pd)))?.AvatarUrl; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException) { return null; }
    }

    private static EaPlayer Stranger(string pd, string name) => new(pd, null, name.Length > 0 ? name : "Unknown player", null, null, null, null);

    public FriendRow? RowFor(string pd) => _rows.FirstOrDefault(r => r.Player.Pd == pd);

    public string Summary { get; private set; } = "";

    public int RequestCount => Requests.Count;
    public int BadgeCount => RequestCount + _rows.Sum(r => r.Unread);
    public bool HasBadge => BadgeCount > 0;

    public int HiddenOffline { get; private set; }
    public bool HasHiddenOffline => HiddenOffline > 0;
    public string HiddenOfflineText => $"Show {HiddenOffline} more";
    public Command ShowAllOfflineCommand { get; }

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public bool NoPresence => _host.Host is null;

    public string SearchText { get => _searchText; set { if (Set(ref _searchText, value ?? "")) UiTask.Run(SearchAsync(now: false)); } }
    public bool IsSearching => SearchText.Trim().Length > 0;
    public string? SearchNote { get; private set; }
    public bool HasSearchNote => SearchNote is not null;
    public ObservableCollection<ResultRow> Results { get; } = new();
    public Command SearchCommand { get; }
    public Command ClearSearchCommand { get; }

    public Task ReloadForAccountAsync()
    {
        _overview = null;
        SearchText = "";
        _gravatarsLoading = null;
        _gravatars = new Dictionary<string, string>();
        Requests.Clear();
        Sent.Clear();
        Blocked.Clear();
        Groups.Clear();
        _rows = [];
        Summary = "";
        _servers.FriendNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _servers.PendingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in new[] { nameof(HasRequests), nameof(HasSent), nameof(HasBlocked), nameof(Summary), nameof(RequestCount), nameof(BadgeCount), nameof(HasBadge), nameof(HiddenOffline), nameof(HasHiddenOffline), nameof(HiddenOfflineText), nameof(NoPresence) })
            OnPropertyChanged(n);
        return LoadAsync();
    }

    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(1), RetryAfter = TimeSpan.FromSeconds(10);
    private DateTime _loadedAt;

    public void Freshen()
    {
        if (!IsLoading && DateTime.UtcNow - _loadedAt > (_overview is null ? RetryAfter : StaleAfter)) UiTask.Run(LoadAsync());
    }

    public async Task LoadAsync()
    {
        _loadedAt = DateTime.UtcNow;
        IsLoading = _overview is null;
        _gravatarsLoading ??= Task.Run(async () => _gravatars = await _locator.GravatarHashesAsync());
        try
        {
            await _gravatarsLoading;
            _overview = await Task.Run(() => _hub.GetAsync());
            _host.Host?.Chat.UpdatePeople(_overview);
            _servers.FriendNames = _overview.Friends.Select(f => f.DisplayName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _servers.PendingNames = _overview.Outgoing.Select(r => r.Player.DisplayName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException) { }
        finally { IsLoading = false; }
        Rebuild();
    }

    private void Rebuild()
    {
        if (_overview is not { } o) return;
        var presence = _host.Presence;
        Update(Requests, o.Incoming.Select(r => new RequestRow(r.Player,
                new Command(() => UiTask.Run(AnswerAsync(RequestAnswer.Accept, r.Player))),
                new Command(() => UiTask.Run(AnswerAsync(RequestAnswer.Decline, r.Player)))) { Avatar = AvatarOf(r.Player), Menu = MenuOf(r.Player) }), (a, b) => a.Player == b.Player);
        Update(Sent, o.Outgoing.Select(r => new SentRow(r.Player, new Command(() => UiTask.Run(AnswerAsync(RequestAnswer.Cancel, r.Player)))) { Avatar = AvatarOf(r.Player), Menu = MenuOf(r.Player) }),
            (a, b) => a.Player == b.Player);
        Update(Blocked, o.Blocked.OrderBy(b => b.DisplayName, StringComparer.OrdinalIgnoreCase).Select(b => new BlockedRow(b, new Command(() => UiTask.Run(UnblockAsync(b))))),
            (a, b) => a.Player == b.Player);

        (RequestsSection.Count, SentSection.Count, BlockedSection.Count) = (Requests.Count, Sent.Count, Blocked.Count);

        _unread = CurrentUnread();
        var unread = _unread.ToDictionary(c => c.Pd, c => c.Unread, StringComparer.Ordinal);
        var known = _rows.DistinctBy(r => r.Player.Pd).ToDictionary(r => r.Player.Pd, StringComparer.Ordinal);
        var favorites = _settings.Load().FavoriteFriends.ToHashSet(StringComparer.Ordinal);
        var rows = o.Friends.Select(f =>
        {
            var p = presence.GetValueOrDefault(f.Pd);
            var online = PresenceBook.IsOnline(p);
            var canJoin = online && FriendLocator.GameOf(p) is not null;
            return new FriendRow(f, Describe(p), p?.InGame == true && online, online, canJoin, new Command(() => UiTask.Run(JoinAsync(f, _host.Presence.GetValueOrDefault(f.Pd)))))
            {
                ServerDetail = online ? ServerDetailOf(p) : null,
                IsAway = online && p?.Basic == BasicPresence.Away,
                Avatar = AvatarOf(f),
                IsFavorite = favorites.Contains(f.Pd),
                ToggleFavorite = new Command(() => ToggleFavorite(f)),
                Message = _host.Host is null ? null : new Command(() => _navigation.ShowChat(f.Pd, f.DisplayName)),
                Unread = unread.GetValueOrDefault(f.Pd),
                Remove = new Command(() => UiTask.Run(RemoveAsync(f))),
                Block = new Command(async () => { if (await _blocking.BlockAsync(f.DisplayName, f)) await LoadAsync(); }),
                OpenProfile = new Command(() => OpenUrl(ServerBrowser.ProfileUrl("bf3", f.DisplayName))),
                OpenEaProfile = new Command(() => _navigation.ShowPlayer(f.Pd, f.DisplayName)),
                CopyName = new Command(() => UiTask.Run(_ui.CopyAsync(f.DisplayName))),
            };
        }).Concat((_host.Host?.Chat.Book.All ?? []).Where(IsOtherChat).Select(c => OtherChat(Stranger(c.Pd, c.Name), c.Unread))).Select(r => known.GetValueOrDefault(r.Player.Pd) is { } same && same.LooksLike(r) ? same : r).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        _rows = rows;
        Summary = $"{rows.Count(r => r.Online)} online";
        var groups = new List<FriendGroup>();
        var messaged = rows.Where(r => r.HasUnread).ToList();
        if (messaged.Count > 0) groups.Add(Group("New messages", messaged, messaged.Count));
        rows = rows.Where(r => !r.HasUnread).ToList();
        var pinned = rows.Where(r => r.IsFavorite).OrderBy(r => r.Online ? 0 : 1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (pinned.Count > 0) groups.Add(Group("Favorites", pinned, pinned.Count));
        rows = rows.Where(r => !r.IsFavorite).ToList();
        var others = rows.Where(r => !r.IsFriend).ToList();
        rows = rows.Where(r => r.IsFriend).ToList();
        var offline = rows.Where(r => r.Offline).ToList();
        HiddenOffline = _showAllOffline ? 0 : Math.Max(0, offline.Count - OfflineShown);
        var playing = rows.Where(r => r.InGame).ToList();
        var online = rows.Where(r => r.Online && !r.InGame).ToList();
        if (playing.Count > 0) groups.Add(Group("Playing", playing, playing.Count));
        if (online.Count > 0) groups.Add(Group("Online", online, online.Count));
        if (others.Count > 0) groups.Add(Group("Other chats", others, others.Count));
        if (offline.Count > 0) groups.Add(Group("Offline", offline.Take(_showAllOffline ? offline.Count : OfflineShown).ToList(), offline.Count));
        Update(Groups, groups, (a, b) => a.Section == b.Section && a.Friends.SequenceEqual(b.Friends, ReferenceEqualityComparer.Instance));
        ShowResults();
        Rebuilt?.Invoke();
        foreach (var n in new[] { nameof(HasRequests), nameof(HasSent), nameof(HasBlocked), nameof(Summary), nameof(RequestCount), nameof(BadgeCount), nameof(HasBadge), nameof(HiddenOffline), nameof(HasHiddenOffline), nameof(HiddenOfflineText), nameof(NoPresence) })
            OnPropertyChanged(n);
    }

    private PlayerMenu MenuOf(EaPlayer player) => new(
        new Command(() => _navigation.ShowChat(player.Pd, player.DisplayName, AvatarOf(player))),
        new Command(() => _navigation.ShowPlayer(player.Pd, player.DisplayName)),
        new Command(() => OpenUrl(ServerBrowser.ProfileUrl("bf3", player.DisplayName))),
        new Command(() => UiTask.Run(_ui.CopyAsync(player.DisplayName))),
        new Command(async () => { if (await _blocking.BlockAsync(player.DisplayName, player)) await LoadAsync(); }));

    private FriendRow OtherChat(EaPlayer player, int unread) => OtherChat(player, unread, ResultOf(player));

    private FriendRow OtherChat(EaPlayer player, int unread, ResultRow person) =>
        new(player, person.HasRelation ? person.Relation : "Not your friend", false, false, false, new Command(() => { }))
    {
        IsFriend = false,
        Close = new Command(() => CloseChat(player.Pd)),
        Add = person.Add,
        CanAdd = person.CanAdd,
        AddText = person.AddTip,
        Avatar = StrangerAvatar(player.Pd, player.DisplayName),
        Message = new Command(() => _navigation.ShowChat(player.Pd, player.DisplayName)),
        Unread = unread,
        Block = new Command(async () => { if (await _blocking.BlockAsync(player.DisplayName, player)) await LoadAsync(); }),
        OpenProfile = new Command(() => OpenUrl(ServerBrowser.ProfileUrl("bf3", player.DisplayName))),
        OpenEaProfile = new Command(() => _navigation.ShowPlayer(player.Pd, player.DisplayName)),
        CopyName = new Command(() => UiTask.Run(_ui.CopyAsync(player.DisplayName))),
    };

    private static void Update<T>(ObservableCollection<T> shown, IEnumerable<T> wanted, Func<T, T, bool> same)
    {
        var rows = wanted.ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= shown.Count) shown.Add(rows[i]);
            else if (!same(shown[i], rows[i])) shown[i] = rows[i];
        }
        while (shown.Count > rows.Count) shown.RemoveAt(shown.Count - 1);
    }

    private AvatarView AvatarOf(EaPlayer player)
    {
        if (_avatarViews.TryGetValue(player.Pd, out var known)) return known;
        var view = new AvatarView(_avatars, player.Pd, player.DisplayName, player.AvatarUrl, _gravatars.GetValueOrDefault(player.DisplayName.ToLowerInvariant()));
        _avatarViews[player.Pd] = view;
        return view;
    }

    private void ToggleFavorite(EaPlayer friend)
    {
        _settings.Update(s =>
        {
            var list = s.FavoriteFriends.Where(pd => pd != friend.Pd).ToList();
            if (list.Count == s.FavoriteFriends.Count) list.Add(friend.Pd);
            return s with { FavoriteFriends = list };
        });
        Rebuild();
    }

    private async Task UnblockAsync(EaPlayer player)
    {
        try
        {
            var result = await Task.Run(() => _hub.UnblockAsync(player.Pd));
            if (result.Ok) _reporter.Info(result.Message); else _reporter.Warn(result.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            _reporter.Warn($"Couldn't unblock {player.DisplayName}: {ex.Message}");
        }
        await LoadAsync();
    }

    private async Task RemoveAsync(EaPlayer friend)
    {
        if (await _ui.AskAsync($"Remove {friend.DisplayName}?", "They're no longer your friend on EA, here and in every EA game. You can send them a request again any time.",
                new DialogChoice("Cancel"), new DialogChoice("Remove", Danger: true)) != "Remove") return;
        try
        {
            var result = await Task.Run(() => _hub.RemoveAsync(friend));
            if (result.Ok) _reporter.Info(result.Message); else _reporter.Warn(result.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            _reporter.Warn($"Couldn't remove {friend.DisplayName}: {ex.Message}");
        }
        await LoadAsync();
    }

    private static void OpenUrl(string? url) => Links.Open(url);

    private readonly HashSet<string> _fetchingLists = new(StringComparer.OrdinalIgnoreCase);

    private string? ServerDetailOf(FriendPresence? p)
    {
        if (p?.Snow is not { Game: { } game, Server: { Length: > 0 } guid } || game is not ("bf3" or "bf4" or "bfh" or "vu")) return null;
        if (!_servers.IsFresh(game, TimeSpan.FromMinutes(2)) && _fetchingLists.Add(game))
            UiTask.Run(Task.Run(async () =>
            {
                try { await _servers.GetAsync(game, refresh: true); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException) { }
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { _fetchingLists.Remove(game); Rebuild(); });
            }));
        return _servers.TryFind(game, guid) is { } server ? ServerListCache.Describe(server) : null;
    }

    private static string Describe(FriendPresence? p)
    {
        var text = PresenceBook.Describe(p);
        if (p?.Snow is { ServerName: { Length: > 0 } server }) text += $" · {server}";
        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    private readonly MapDlcCheck _mapCheck;
    private readonly ServerPasswords _passwords;
    private readonly PlayerBlocking _blocking;

    private async Task JoinAsync(EaPlayer friend, FriendPresence? presence) =>
        await _join.RunAsync($"Finding {friend.DisplayName}'s server", null, async (say, ct) =>
        {
            var found = await Task.Run(() => _locator.LocateAsync(new[] { new FriendStatus(friend, presence) }, _reporter.Background, ct), ct);
            if (found.Count == 0) { _reporter.Warn($"Couldn't find {friend.DisplayName}'s server."); return false; }
            var at = found[0];
            if (!await _mapCheck.ConfirmAsync(at.Game, at.Server, cancellationToken: ct)) { _join.CancelCommand.Execute(null); return false; }
            var (go, password) = await _passwords.AskAsync(at.Game, at.Server, at.ServerName);
            if (!go) { _join.CancelCommand.Execute(null); return false; }
            _join.Step($"Joining {friend.DisplayName}'s squad", at.ServerName);
            var profile = at.Game == "vu" ? null : await _resolver.ResolveAsync(at.Game, null, ct);
            return await _host.JoinAsync(profile, at.Game, at.Server, at.PersonaId, cancellationToken: ct, reporter: say, password: password);
        });

    private async Task AnswerAsync(RequestAnswer answer, EaPlayer player)
    {
        var result = await Task.Run(() => _hub.AnswerAsync(answer, player.Pd));
        if (result.Ok) _reporter.Info(result.Message); else _reporter.Warn(result.Message);
        if (result.Ok && answer == RequestAnswer.Cancel) _servers.PendingNames.Remove(player.DisplayName);
        await LoadAsync();
    }

    private async Task SearchAsync(bool now)
    {
        var search = ++_search;
        var text = SearchText.Trim();
        if (text != _foundFor) (_found, _foundFor) = ([], null);
        _isSearchRunning = text.Length >= ShortestSearch;
        _searchError = null;
        _searchedExactly = false;
        ShowResults();
        if (!_isSearchRunning) return;
        if (!now) await Task.Delay(SearchDelay);
        if (search != _search) return;
        try
        {
            var found = await Task.Run(() => _hub.SearchAsync(text, ResultsShown, exactToo: false));
            if (search != _search) return;
            (_found, _foundFor) = (found.OrderBy(p => FriendsHub.Matches(p, text) ? 0 : 1).ToList(), text);
            if (now && !found.Any(p => FriendsHub.Matches(p, text)))
            {
                ShowResults();
                var exact = await Task.Run(() => _hub.FindPlayerAsync(text));
                if (search != _search) return;
                if (exact is not null) _found = [exact, .. _found];
                _searchedExactly = true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException or Snow.Content.Library.SalGraphQlException)
        {
            if (search != _search) return;
            _searchError = $"Couldn't search: {ex.Message}";
        }
        _isSearchRunning = false;
        ShowResults();
    }

    private void ShowResults()
    {
        var text = SearchText.Trim();
        var friends = text.Length == 0 ? [] : _overview?.Friends.Where(f => f.DisplayName.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase) ?? Enumerable.Empty<EaPlayer>();
        Update(Results, friends.Concat(text.Length == 0 ? [] : _found).DistinctBy(p => p.Pd).Where(p => p.Pd != _overview?.MyPd).Select(ResultOf),
            (a, b) => a.Player.Pd == b.Player.Pd && a.Relation == b.Relation);
        SearchNote = text.Length == 0 ? null
            : _searchError
              ?? (text.Length < ShortestSearch ? $"Type {ShortestSearch} letters or more to search all EA players."
                : _isSearchRunning ? "Searching ..."
                : _searchedExactly ? Results.Count == 0 ? "No players found." : null
                : Results.Any(x => FriendsHub.Matches(x.Player, text)) ? null
                : Results.Count == 0 ? "No players found. Press Enter to look for exactly this EA ID." : "Not there? Press Enter to look for exactly this EA ID.");
        foreach (var n in new[] { nameof(IsSearching), nameof(SearchNote), nameof(HasSearchNote) }) OnPropertyChanged(n);
    }

    public event Action? Rebuilt;

    public ResultRow? RelationTo(string pd, string name) => _overview is null || pd == _overview.MyPd ? null : ResultOf(Stranger(pd, name));

    private ResultRow ResultOf(EaPlayer player)
    {
        var o = _overview;
        var friend = o?.Friends.Any(f => f.Pd == player.Pd) ?? player.Relationship == "FRIEND";
        var asked = o?.Incoming.Any(r => r.Player.Pd == player.Pd) == true;
        var sent = o?.Outgoing.Any(r => r.Player.Pd == player.Pd) == true;
        var blocked = o?.Blocked.Any(b => b.Pd == player.Pd) == true;
        var relation = friend ? RowFor(player.Pd)?.Status ?? "Your friend" : asked ? "Wants to be your friend" : sent ? "Friend request sent" : blocked ? "Blocked" : "";
        return new ResultRow(player, relation, MenuOf(player), new Command(() => UiTask.Run(asked ? AnswerAsync(RequestAnswer.Accept, player) : AddAsync(player))))
        {
            Avatar = RowFor(player.Pd)?.Avatar ?? (player.AvatarUrl is null ? StrangerAvatar(player.Pd, player.DisplayName) : AvatarOf(player)),
            CanAdd = !friend && !sent && !blocked,
            AddTip = asked ? "Accept friend request" : "Add friend",
        };
    }

    private async Task AddAsync(EaPlayer player)
    {
        try
        {
            var result = await Task.Run(() => _hub.SendRequestAsync(player.Pd));
            if (result.Ok) _reporter.Info($"Friend request sent to {player.DisplayName}.");
            else _reporter.Warn($"EA didn't send the request to {player.DisplayName}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            _reporter.Warn($"Couldn't send {player.DisplayName} a friend request: {ex.Message}");
            return;
        }
        await LoadAsync();
    }
}
