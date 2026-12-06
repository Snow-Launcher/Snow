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

    public bool IsFavorite { get; init; }
    public string FavoriteText => IsFavorite ? "Remove from favorites" : "Add to favorites";
    public Command? ToggleFavorite { get; init; }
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
}

public sealed record BlockedRow(EaPlayer Player, Command Unblock)
{
    public string Name => Player.DisplayName;
}

public sealed record SentRow(EaPlayer Player, Command Withdraw)
{
    public AvatarView? Avatar { get; init; }
    public string Name => Player.DisplayName;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed record RequestRow(EaPlayer Player, Command Accept, Command Decline)
{
    public AvatarView? Avatar { get; init; }
    public string Name => Player.DisplayName;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed record FriendGroup(string Title, IReadOnlyList<FriendRow> Friends, int Total)
{
    public string Count => $"{Total}";
}

public sealed class FriendsViewModel : ObservableObject
{
    private const int OfflineShown = 8;

    private readonly FriendsHub _hub;
    private readonly FriendLocator _locator;
    private readonly GameResolver _resolver;
    private readonly AppHost _host;
    private readonly GuiReporter _reporter;
    private FriendsOverview? _overview;
    private string _addName = "";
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

    public FriendsViewModel(FriendsHub hub, FriendLocator locator, GameResolver resolver, AppHost host, GuiReporter reporter, ServerListCache servers, AvatarStore avatars,
        ISettingsStore settings, AppUi ui, JoinStatusViewModel join, MapDlcCheck mapCheck, ServerPasswords passwords, PlayerBlocking blocking, AppNavigation navigation)
    {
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
        AddCommand = new Command(() => UiTask.Run(AddAsync()));
        ShowAllOfflineCommand = new Command(() => { _showAllOffline = true; Rebuild(); });
        host.Changed += Rebuild;
    }

    public ObservableCollection<RequestRow> Requests { get; } = new();
    public bool HasRequests => Requests.Count > 0;

    public ObservableCollection<SentRow> Sent { get; } = new();
    public bool HasSent => Sent.Count > 0;

    public ObservableCollection<BlockedRow> Blocked { get; } = new();
    public bool HasBlocked => Blocked.Count > 0;
    public ObservableCollection<FriendGroup> Groups { get; } = new();

    public FriendRow? RowFor(string pd) => Groups.SelectMany(g => g.Friends).FirstOrDefault(r => r.Player.Pd == pd);

    public string Summary { get; private set; } = "";

    public int RequestCount => Requests.Count;
    public bool HasRequestBadge => RequestCount > 0;

    public int HiddenOffline { get; private set; }
    public bool HasHiddenOffline => HiddenOffline > 0;
    public string HiddenOfflineText => $"Show {HiddenOffline} more";
    public Command ShowAllOfflineCommand { get; }

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
    public bool NoPresence => _host.Host is null;

    public string AddName { get => _addName; set => Set(ref _addName, value); }
    public Command AddCommand { get; }

    public Task ReloadForAccountAsync()
    {
        _overview = null;
        _gravatarsLoading = null;
        _gravatars = new Dictionary<string, string>();
        Requests.Clear();
        Sent.Clear();
        Blocked.Clear();
        Groups.Clear();
        Summary = "";
        _servers.FriendNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _servers.PendingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in new[] { nameof(HasRequests), nameof(HasSent), nameof(HasBlocked), nameof(Summary), nameof(RequestCount), nameof(HasRequestBadge), nameof(HiddenOffline), nameof(HasHiddenOffline), nameof(HiddenOfflineText), nameof(NoPresence) })
            OnPropertyChanged(n);
        return LoadAsync();
    }

    public async Task LoadAsync()
    {
        IsLoading = _overview is null;
        _gravatarsLoading ??= Task.Run(async () => _gravatars = await _locator.GravatarHashesAsync());
        try
        {
            await _gravatarsLoading;
            _overview = await Task.Run(() => _hub.GetAsync());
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
        Requests.Clear();
        foreach (var r in o.Incoming)
            Requests.Add(new RequestRow(r.Player,
                new Command(() => UiTask.Run(AnswerAsync(RequestAnswer.Accept, r.Player))),
                new Command(() => UiTask.Run(AnswerAsync(RequestAnswer.Decline, r.Player)))) { Avatar = AvatarOf(r.Player) });

        Sent.Clear();
        foreach (var r in o.Outgoing)
            Sent.Add(new SentRow(r.Player, new Command(() => UiTask.Run(AnswerAsync(RequestAnswer.Cancel, r.Player)))) { Avatar = AvatarOf(r.Player) });

        Blocked.Clear();
        foreach (var b in o.Blocked.OrderBy(b => b.DisplayName, StringComparer.OrdinalIgnoreCase))
            Blocked.Add(new BlockedRow(b, new Command(() => UiTask.Run(UnblockAsync(b)))));

        var favorites = _settings.Load().FavoriteFriends.ToHashSet(StringComparer.Ordinal);
        var rows = o.Friends.Select(f =>
        {
            var p = presence.GetValueOrDefault(f.Pd);
            var online = PresenceBook.IsOnline(p);
            var canJoin = online && FriendLocator.GameOf(p) is not null;
            return new FriendRow(f, Describe(p), p?.InGame == true && online, online, canJoin, new Command(() => UiTask.Run(JoinAsync(f, p))))
            {
                ServerDetail = online ? ServerDetailOf(p) : null,
                IsAway = online && p?.Basic == BasicPresence.Away,
                Avatar = AvatarOf(f),
                IsFavorite = favorites.Contains(f.Pd),
                ToggleFavorite = new Command(() => ToggleFavorite(f)),
                Remove = new Command(() => UiTask.Run(RemoveAsync(f))),
                Block = new Command(async () => { if (await _blocking.BlockAsync(f.DisplayName, f)) await LoadAsync(); }),
                OpenProfile = new Command(() => OpenUrl(ServerBrowser.ProfileUrl("bf3", f.DisplayName))),
                OpenEaProfile = new Command(() => _navigation.ShowPlayer(f.Pd, f.DisplayName)),
                CopyName = new Command(() => UiTask.Run(_ui.CopyAsync(f.DisplayName))),
            };
        }).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        Summary = $"{rows.Count(r => r.Online)} online";
        Groups.Clear();
        var pinned = rows.Where(r => r.IsFavorite).OrderBy(r => r.Online ? 0 : 1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (pinned.Count > 0) Groups.Add(new FriendGroup("Favorites", pinned, pinned.Count));
        rows = rows.Where(r => !r.IsFavorite).ToList();
        var offline = rows.Where(r => r.Offline).ToList();
        HiddenOffline = _showAllOffline ? 0 : Math.Max(0, offline.Count - OfflineShown);
        var playing = rows.Where(r => r.InGame).ToList();
        var online = rows.Where(r => r.Online && !r.InGame).ToList();
        if (playing.Count > 0) Groups.Add(new FriendGroup("Playing", playing, playing.Count));
        if (online.Count > 0) Groups.Add(new FriendGroup("Online", online, online.Count));
        if (offline.Count > 0) Groups.Add(new FriendGroup("Offline", offline.Take(_showAllOffline ? offline.Count : OfflineShown).ToList(), offline.Count));
        foreach (var n in new[] { nameof(HasRequests), nameof(HasSent), nameof(HasBlocked), nameof(Summary), nameof(RequestCount), nameof(HasRequestBadge), nameof(HiddenOffline), nameof(HasHiddenOffline), nameof(HiddenOfflineText), nameof(NoPresence) })
            OnPropertyChanged(n);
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

    private async Task AddAsync()
    {
        var name = AddName.Trim();
        if (name.Length == 0) return;
        try
        {
            var result = await Task.Run(() => _hub.SendRequestAsync(name));
            if (result.Ok) { _reporter.Info(result.Message); AddName = ""; }
            else _reporter.Warn(result.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            _reporter.Warn($"Couldn't send {name} a friend request: {ex.Message}");
            return;
        }
        await LoadAsync();
    }
}
