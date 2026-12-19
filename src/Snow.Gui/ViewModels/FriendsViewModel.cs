using System.Collections.ObjectModel;
using Snow.App;
using Snow.Content.Social;
using Snow.Content.Social.Presence;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed partial class FriendsViewModel : ObservableObject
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
    public ObservableCollection<FriendSection> Groups { get; } = new();

    private readonly Dictionary<string, FriendSection> _sections = new(StringComparer.Ordinal);
    public FriendSection RequestsSection => Section("Requests");
    public FriendSection SentSection => Section("Sent");
    public FriendSection BlockedSection => Section("Blocked");
    public FriendSection OfflineSection => Section("Offline");

    private FriendSection Section(string title) =>
        _sections.TryGetValue(title, out var known) ? known : _sections[title] = new FriendSection(title, _settings);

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

    public int BadgeCount => Requests.Count + _rows.Sum(r => r.Unread);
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
        Announce();
        return LoadAsync();
    }

    private void Announce()
    {
        foreach (var n in new[] { nameof(HasRequests), nameof(HasSent), nameof(HasBlocked), nameof(Summary), nameof(BadgeCount), nameof(HasBadge), nameof(HiddenOffline), nameof(HasHiddenOffline), nameof(HiddenOfflineText), nameof(NoPresence) })
            OnPropertyChanged(n);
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
                Menu = MenuOf(f),
            };
        }).Concat((_host.Host?.Chat.Book.All ?? []).Where(IsOtherChat).Select(OtherChat))
            .Select(r => known.GetValueOrDefault(r.Player.Pd) is { } same && same.LooksLike(r) ? same : r)
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        _rows = rows;
        Summary = $"{rows.Count(r => r.Online)} online";
        var groups = new List<FriendSection>();
        void Add(string title, IReadOnlyList<FriendRow> friends, int shown = int.MaxValue)
        {
            if (friends.Count == 0) return;
            var section = Section(title);
            section.Count = friends.Count;
            Update(section.Friends, friends.Take(shown), ReferenceEquals);
            groups.Add(section);
        }
        Add("New messages", rows.Where(r => r.HasUnread).ToList());
        rows = rows.Where(r => !r.HasUnread).ToList();
        Add("Favorites", rows.Where(r => r.IsFavorite).OrderBy(r => r.Online ? 0 : 1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList());
        rows = rows.Where(r => !r.IsFavorite).ToList();
        var friends = rows.Where(r => r.IsFriend).ToList();
        var offline = friends.Where(r => r.Offline).ToList();
        HiddenOffline = _showAllOffline ? 0 : Math.Max(0, offline.Count - OfflineShown);
        Add("Playing", friends.Where(r => r.InGame).ToList());
        Add("Online", friends.Where(r => r.Online && !r.InGame).ToList());
        Add("Other chats", rows.Where(r => !r.IsFriend).ToList());
        Add("Offline", offline, _showAllOffline ? int.MaxValue : OfflineShown);
        Update(Groups, groups, ReferenceEquals);
        ShowResults();
        Rebuilt?.Invoke();
        Announce();
    }

    private PlayerMenu MenuOf(EaPlayer player) => new(
        new Command(() => _navigation.ShowChat(player.Pd, player.DisplayName, AvatarOf(player))),
        new Command(() => _navigation.ShowPlayer(player.Pd, player.DisplayName)),
        new Command(() => OpenUrl(ServerBrowser.ProfileUrl("bf3", player.DisplayName))),
        new Command(() => UiTask.Run(_ui.CopyAsync(player.DisplayName))),
        new Command(() => UiTask.Run(_blocking.BlockAsync(player.DisplayName, player))));

    private FriendRow OtherChat(ChatConversation chat)
    {
        var player = Stranger(chat.Pd, chat.Name);
        var person = ResultOf(player);
        return new(player, person.HasRelation ? person.Relation : "Not your friend", false, false, false, new Command(() => { }))
        {
            IsFriend = false,
            Close = new Command(() => CloseChat(player.Pd)),
            Add = person.Add,
            CanAdd = person.CanAdd,
            AddText = person.AddTip,
            Avatar = StrangerAvatar(player.Pd, player.DisplayName),
            Message = new Command(() => _navigation.ShowChat(player.Pd, player.DisplayName)),
            Unread = chat.Unread,
            Menu = person.Menu,
        };
    }

    private static void Update<T>(ObservableCollection<T> shown, IEnumerable<T> wanted, Func<T, T, bool> same)
    {
        var rows = wanted.ToList();
        for (var i = shown.Count - 1; i >= 0; i--)
            if (!rows.Any(r => same(shown[i], r))) shown.RemoveAt(i);
        for (var i = 0; i < rows.Count; i++)
        {
            var at = i;
            while (at < shown.Count && !same(shown[at], rows[i])) at++;
            if (at == shown.Count) shown.Insert(i, rows[i]);
            else if (at != i) shown.Move(at, i);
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
}
