using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Snow.App;
using Snow.Content.Social;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class PlayerGameCard(PlayerOwnedItem item, bool shared) : ObservableObject
{
    private Bitmap? _cover;

    public string Name => item.Name;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public bool Shared => shared;
    public string Tip => shared ? $"{Name}\nYou have it too." : Name;
    public Bitmap? Cover { get => _cover; private set { if (Set(ref _cover, value)) OnPropertyChanged(nameof(HasCover)); } }
    public bool HasCover => Cover is not null;

    public async Task LoadAsync(GameCoverStore covers)
    {
        if (item.Slug is not { Length: > 0 } slug) return;
        var cover = await covers.GetAsync(slug);
        Dispatcher.UIThread.Post(() => Cover = cover);
    }
}

public sealed record PlayerFriendCard(string Name, AvatarView Avatar, string Tag, Command Open)
{
    public bool HasTag => Tag.Length > 0;
}

public sealed class PlayerViewModel : ObservableObject
{
    private readonly FriendsHub _hub;
    private readonly AvatarStore _avatars;
    private readonly GameCoverStore _covers;
    private readonly LibraryViewModel _library;
    private readonly PlayerRequests _requests;
    private readonly PlayerBlocking _blocking;
    private readonly AppUi _ui;
    private readonly Stack<(string? Pd, string Name)> _history = new();
    private (string? Pd, string Name) _current;
    private PlayerProfile? _profile;
    private bool _isLoading;
    private string _error = "";
    private int _loadId;

    public PlayerViewModel(FriendsHub hub, AvatarStore avatars, GameCoverStore covers, LibraryViewModel library, PlayerRequests requests, PlayerBlocking blocking, AppUi ui)
    {
        _hub = hub;
        _avatars = avatars;
        _covers = covers;
        _library = library;
        _requests = requests;
        _blocking = blocking;
        _ui = ui;
        BackCommand = new Command(Back);
        AddFriendCommand = new Command(() => UiTask.Run(AddFriendAsync()));
        WithdrawCommand = new Command(() => UiTask.Run(WithdrawAsync()));
        MessageCommand = new Command(() => { if (_profile is { } p) _requests.OpenChat(p.Player.Pd, Name); });
        CopyNameCommand = new Command(() => UiTask.Run(_ui.CopyAsync(Name)));
        BlockCommand = new Command(() => UiTask.Run(_blocking.BlockAsync(Name, _profile?.Player)));
        ShowAllFriendsCommand = new Command(() => { _allFriends = true; BuildFriends(); });
        requests.Changed += () => Dispatcher.UIThread.Post(RelationChanged);
    }

    public event Action? Closed;

    public Command BackCommand { get; }
    public Command AddFriendCommand { get; }
    public Command WithdrawCommand { get; }
    public Command MessageCommand { get; }
    public Command CopyNameCommand { get; }
    public Command BlockCommand { get; }
    public Command ShowAllFriendsCommand { get; }

    public string Name => _profile?.Player.DisplayName ?? _current.Name;
    public AvatarView? Avatar { get; private set; }
    public string BackText => _history.Count > 0 ? $"Back to {_history.Peek().Name}" : "Back";

    public bool IsLoading { get => _isLoading; private set { if (Set(ref _isLoading, value)) OnPropertyChanged(nameof(HasContent)); } }
    public string Error { get => _error; private set { if (Set(ref _error, value)) { OnPropertyChanged(nameof(HasError)); OnPropertyChanged(nameof(HasContent)); } } }
    public bool HasError => Error.Length > 0;
    public bool HasContent => !IsLoading && !HasError && _profile is not null;

    private string Relationship => _profile?.Player.Relationship ?? "";
    public bool IsSelf => Relationship == "SELF";
    public bool IsFriend => Relationship == "FRIEND" || _requests.IsFriend(Name);
    public bool IsPending => !IsFriend && _requests.IsPending(Name);
    public bool CanAdd => _profile is not null && !IsSelf && !IsFriend && !IsPending;
    public bool CanBlock => _profile is not null && !IsSelf;
    public string RelationText => IsSelf ? "You" : IsFriend ? "Your friend" : IsPending ? "Friend request sent" : "Not your friend";
    public string MutualText => _profile is { MutualFriends: > 0 } p && !IsSelf ? $"{p.MutualFriends} friends in common" : "";
    public bool HasMutual => MutualText.Length > 0;

    public IReadOnlyList<PlayerGameCard> Games { get; private set; } = [];
    public bool HasGames => Games.Count > 0;
    public string GamesTitle => $"Games · {Games.Count}";
    public string SharedText => Games.Count(g => g.Shared) is var n and > 0 ? $"{n} you have too" : "";
    public bool HasShared => SharedText.Length > 0;

    public IReadOnlyList<string> Addons { get; private set; } = [];
    public bool HasAddons => Addons.Count > 0;
    public string AddonsTitle => $"Add-ons · {Addons.Count}";
    public string ExtrasText { get; private set; } = "";
    public bool HasExtras => ExtrasText.Length > 0;
    public string NoGamesText => _profile is { Owned.Count: 0 } ? "No games shown. They hide them in their EA privacy settings, or have none on EA." : "";
    public bool HasNoGames => NoGamesText.Length > 0;

    private bool _allFriends;
    private const int FriendsShown = 60;
    public IReadOnlyList<PlayerFriendCard> Friends { get; private set; } = [];
    public bool HasFriends => Friends.Count > 0;
    public string FriendsTitle => $"Friends · {_profile?.FriendsTotal ?? 0}";
    public int HiddenFriends => (_profile?.Friends.Count ?? 0) - Friends.Count;
    public bool HasHiddenFriends => HiddenFriends > 0;
    public string HiddenFriendsText => $"Show {HiddenFriends} more";
    public string NoFriendsText => _profile is { Friends.Count: 0 } ? "No friends shown. They hide them in their EA privacy settings, or have none." : "";
    public bool HasNoFriends => NoFriendsText.Length > 0;

    public void Show(string? pd, string name)
    {
        _history.Clear();
        Open(pd, name);
    }

    private void Open(string? pd, string name)
    {
        _current = (pd, name);
        UiTask.Run(LoadAsync());
    }

    private void OpenFriend(EaPlayer player)
    {
        _history.Push((_profile?.Player.Pd ?? _current.Pd, Name));
        Open(player.Pd, player.DisplayName);
    }

    private void Back()
    {
        if (_history.Count == 0) { Closed?.Invoke(); return; }
        var (pd, name) = _history.Pop();
        Open(pd, name);
    }

    private static readonly TimeSpan ProfileFresh = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, (PlayerProfile Profile, DateTime At)> _profiles = new();
    private readonly Dictionary<string, string> _pdByName = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadAsync()
    {
        var id = ++_loadId;
        _allFriends = false;
        Error = "";
        var pd = _current.Pd ?? _pdByName.GetValueOrDefault(_current.Name);
        if (pd is not null && _profiles.TryGetValue(pd, out var cached))
        {
            Apply(cached.Profile);
            IsLoading = false;
            Refresh();
            if (DateTime.UtcNow - cached.At < ProfileFresh) return;
        }
        else
        {
            _profile = null;
            Avatar = new AvatarView(_avatars, _current.Pd ?? "name-" + _current.Name, _current.Name, null, null);
            Avatar.Load();
            Games = [];
            Addons = [];
            Friends = [];
            ExtrasText = "";
            IsLoading = true;
            Refresh();
        }
        try
        {
            if (pd is null)
            {
                var found = await Task.Run(() => _hub.FindPlayerAsync(_current.Name));
                if (id != _loadId) return;
                if (found is null) { Error = $"EA has no player called {_current.Name}."; return; }
                pd = found.Pd;
                _pdByName[_current.Name] = pd;
                _current = (pd, found.DisplayName);
            }
            var profile = await Task.Run(() => _hub.GetProfileAsync(pd));
            if (id != _loadId) return;
            if (profile is null) { if (_profile is null) Error = $"EA returned no profile for {_current.Name}."; return; }
            _profiles[pd] = (profile, DateTime.UtcNow);
            _pdByName[profile.Player.DisplayName] = pd;
            Apply(profile);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException or Snow.Content.Library.SalGraphQlException)
        {
            if (id == _loadId && _profile is null) Error = $"Couldn't load {_current.Name}: {ex.Message}";
        }
        finally
        {
            if (id == _loadId) { IsLoading = false; Refresh(); }
        }
    }

    private void Apply(PlayerProfile profile)
    {
        _profile = profile;
        Avatar = new AvatarView(_avatars, profile.Player.Pd, profile.Player.DisplayName, profile.Player.AvatarUrl, null);
        Avatar.Load();
        var mine = _library.OwnedSlugs;
        Games = profile.Games.Select(g => new PlayerGameCard(g, g.Slug is { } s && mine.Contains(s))).OrderByDescending(g => g.Shared).ThenBy(g => g.Name).ToList();
        foreach (var g in Games) UiTask.Run(g.LoadAsync(_covers));
        Addons = profile.Addons.Select(a => a.BaseGameElsewhere ? $"{a.Name} (Steam or Epic Games)" : a.Name).ToList();
        ExtrasText = profile.Extras.Any() ? "Betas and extras: " + string.Join(", ", profile.Extras.Select(e => e.Name).Distinct()) : "";
        BuildFriends();
    }

    private void BuildFriends()
    {
        if (_profile is null) return;
        var ordered = _profile.Friends
            .OrderBy(f => f.Relationship switch { "SELF" => 0, "FRIEND" => 1, _ => 2 })
            .ThenBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase);
        Friends = (_allFriends ? ordered : ordered.Take(FriendsShown)).Select(f =>
        {
            var avatar = new AvatarView(_avatars, f.Pd, f.DisplayName, f.AvatarUrl, null);
            avatar.Load();
            var tag = f.Relationship switch { "SELF" => "You", "FRIEND" => "Your friend", _ => "" };
            return new PlayerFriendCard(f.DisplayName, avatar, tag, new Command(() => OpenFriend(f)));
        }).ToList();
        Refresh();
    }

    private async Task AddFriendAsync()
    {
        await _requests.AddFriendAsync(Name);
        RelationChanged();
    }

    private async Task WithdrawAsync()
    {
        await _requests.WithdrawAsync(_requests.PendingName(Name));
        RelationChanged();
    }

    private void RelationChanged()
    {
        foreach (var name in new[] { nameof(IsFriend), nameof(IsPending), nameof(CanAdd), nameof(RelationText) }) OnPropertyChanged(name);
    }

    private void Refresh()
    {
        foreach (var name in new[]
                 {
                     nameof(Name), nameof(Avatar), nameof(BackText), nameof(HasContent), nameof(IsSelf), nameof(CanBlock), nameof(MutualText), nameof(HasMutual),
                     nameof(Games), nameof(HasGames), nameof(GamesTitle), nameof(SharedText), nameof(HasShared), nameof(Addons), nameof(HasAddons), nameof(AddonsTitle),
                     nameof(ExtrasText), nameof(HasExtras), nameof(NoGamesText), nameof(HasNoGames), nameof(Friends), nameof(HasFriends), nameof(FriendsTitle),
                     nameof(HiddenFriends), nameof(HasHiddenFriends), nameof(HiddenFriendsText), nameof(NoFriendsText), nameof(HasNoFriends),
                 })
            OnPropertyChanged(name);
        RelationChanged();
    }
}
