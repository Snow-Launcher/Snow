using System.Collections.ObjectModel;
using Snow.App;
using Snow.Content.Social.Chat;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record ChatLine(string Text, bool Mine, string Time, string? Day)
{
    public bool Theirs => !Mine;
    public bool HasDay => Day is not null;
}

public sealed class ChatViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly FriendsViewModel _friends;
    private readonly GuiReporter _reporter;
    private string? _pd;
    private string _name = "";
    private string _draft = "";
    private string? _error;
    private bool _windowActive;
    private bool _isLoading;

    private readonly Dictionary<string, string> _drafts = new(StringComparer.Ordinal);

    public ChatViewModel(AppHost host, FriendsViewModel friends, AppNavigation navigation, GuiReporter reporter)
    {
        _reporter = reporter;
        _host = host;
        _friends = friends;
        navigation.ChatRequested += (pd, name, avatar) =>
        {
            if (avatar is not null) _friends.KeepAvatar(pd, avatar);
            UiTask.Run(OpenAsync(pd, name));
        };
        host.ChatChanged += pd => { if (pd == _pd) Refresh(); };
        host.Changed += () =>
        {
            if (_pd is null) return;
            if (_host.Host is null) Close(); else Refresh();
        };
        friends.Rebuilt += RelationChanged;
        friends.ChatClosed += pd => { if (pd == _pd) Close(); };
        AddCommand = new Command(() => Person?.Add.Execute(null));
        CloseCommand = new Command(Close);
        SendCommand = new Command(() => UiTask.Run(SendAsync()));
        EarlierCommand = new Command(() => UiTask.Run(LoadEarlierAsync()));
    }

    private ChatConnection? Chat => _host.Host?.Chat;

    public event Action? Opened;

    public bool IsOpen => _pd is not null;

    public string Name { get => _name; private set => Set(ref _name, value); }

    public AvatarView? Avatar => _pd is { } pd ? _friends.AvatarFor(pd, Name) : null;

    public string Status => _pd is { } pd ? Person is { Relation.Length: > 0 } person ? person.Relation : _friends.RowFor(pd)?.Status ?? "Not your friend" : "";

    private ResultRow? Person => _pd is { } pd ? _friends.RelationTo(pd, Name) : null;

    public bool CanAdd => Person?.CanAdd == true;

    public string? AddTip => Person?.AddTip;

    public Command AddCommand { get; }

    private void RelationChanged()
    {
        foreach (var n in new[] { nameof(Avatar), nameof(Status), nameof(CanAdd), nameof(AddTip) }) OnPropertyChanged(n);
    }

    public ObservableCollection<ChatLine> Lines { get; } = new();

    public string Draft { get => _draft; set => Set(ref _draft, value); }

    public string? Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error is not null;

    public bool IsConnected => Chat?.Connected == true;

    public string? Hint => _pd is null || Lines.Count > 0 ? null
        : _host.Host?.Presence == PresenceMode.Off ? "You're offline. Set your status to Online, Away or Invisible to chat."
        : !IsConnected ? "Connecting to EA's chat ..."
        : _isLoading ? "Loading messages ..."
        : IsUnloaded ? "The messages aren't loaded yet."
        : $"No messages yet. Say hi to {Name}.";

    private bool IsUnloaded => _pd is { } pd && Chat?.Book.Get(pd) is { ChannelId: not null, Loaded: false };

    public bool HasHint => Hint is not null;

    public string Placeholder => IsConnected ? "Write a message" : _host.Host?.Presence == PresenceMode.Off ? "You're offline" : "Connecting ...";

    public bool HasEarlier => _pd is { } pd && Chat?.Book.Get(pd)?.HasEarlier == true;

    public Command CloseCommand { get; }
    public Command SendCommand { get; }
    public Command EarlierCommand { get; }

    public bool WindowActive
    {
        get => _windowActive;
        set { _windowActive = value; UpdateViewing(); }
    }

    public bool Shows(string pd) => _windowActive && _pd == pd;

    private void UpdateViewing()
    {
        if (Chat is not { } chat) return;
        chat.Opened = _pd;
        chat.Viewing = _windowActive ? _pd : null;
        chat.MarkViewed();
        if (chat.Viewing is { } pd && IsConnected && IsUnloaded && !_isLoading) UiTask.Run(LoadAsync(chat, pd, Name));
    }

    private async Task OpenAsync(string pd, string name)
    {
        if (Chat is not { } chat)
        {
            _reporter.Warn("Chat isn't available right now.");
            return;
        }
        if (_pd != pd)
        {
            KeepDraft();
            _pd = pd;
            Lines.Clear();
            Draft = _drafts.GetValueOrDefault(pd) ?? "";
        }
        Name = name;
        Error = null;
        _friends.ReopenChat(pd);
        _isLoading = IsUnloaded;
        OnPropertyChanged(nameof(IsOpen));
        UpdateViewing();
        Opened?.Invoke();
        await LoadAsync(chat, pd, name);
    }

    private async Task LoadAsync(ChatConnection chat, string pd, string name)
    {
        _isLoading = IsUnloaded;
        Refresh();
        try { await Task.Run(() => chat.OpenAsync(pd, name)); }
        catch (Exception ex) when (ChatConnection.IsExpected(ex)) { if (_pd == pd) Error = ex.Message; }
        if (_pd != pd) return;
        _isLoading = false;
        Refresh();
    }

    private void KeepDraft()
    {
        if (_pd is not { } pd) return;
        if (Draft.Trim().Length > 0) _drafts[pd] = Draft; else _drafts.Remove(pd);
    }

    private void Close()
    {
        KeepDraft();
        _pd = null;
        _isLoading = false;
        Draft = "";
        Error = null;
        Lines.Clear();
        UpdateViewing();
        OnPropertyChanged(nameof(IsOpen));
    }

    private void Refresh()
    {
        if (_pd is not { } pd) return;
        Show(Describe(Chat?.Book.Get(pd)));
        RelationChanged();
        foreach (var n in new[] { nameof(IsConnected), nameof(Placeholder), nameof(Hint), nameof(HasHint), nameof(HasEarlier) }) OnPropertyChanged(n);
    }

    private static List<ChatLine> Describe(ChatConversation? conversation)
    {
        var lines = new List<ChatLine>();
        DateTime? day = null;
        foreach (var m in conversation?.Messages ?? [])
        {
            var known = m.Sent > DateTimeOffset.UnixEpoch;
            var at = known ? m.Sent.LocalDateTime : default;
            var starts = known && at.Date != day;
            if (starts) day = at.Date;
            lines.Add(new ChatLine(m.Text, m.FromPd != conversation!.Pd, known ? at.ToString("HH:mm", CultureInfo.CurrentCulture) : "", starts ? DayName(at.Date) : null));
        }
        return lines;
    }

    private static string DayName(DateTime day) =>
        day == DateTime.Today ? "Today"
        : day == DateTime.Today.AddDays(-1) ? "Yesterday"
        : day.ToString(day.Year == DateTime.Today.Year ? "dddd, MMMM d" : "MMMM d, yyyy", CultureInfo.CurrentCulture);

    private void Show(List<ChatLine> lines)
    {
        if (!lines.Take(Lines.Count).SequenceEqual(Lines)) Lines.Clear();
        foreach (var line in lines.Skip(Lines.Count)) Lines.Add(line);
    }

    private async Task SendAsync()
    {
        var text = Draft.Trim();
        if (text.Length == 0 || _pd is not { } pd || Chat is not { } chat) return;
        var name = Name;
        Draft = "";
        Error = null;
        try { await Task.Run(() => chat.SendAsync(pd, name, text)); }
        catch (Exception ex) when (ChatConnection.IsExpected(ex))
        {
            if (_pd != pd)
            {
                _drafts[pd] = _drafts.TryGetValue(pd, out var newer) ? $"{text}\n{newer}" : text;
                _reporter.Warn($"Your message to {name} wasn't sent: {ex.Message}");
                return;
            }
            Error = $"Not sent: {ex.Message}";
            Draft = Draft.Length == 0 ? text : $"{text}\n{Draft}";
        }
    }

    private async Task LoadEarlierAsync()
    {
        if (_pd is not { } pd || Chat is not { } chat) return;
        try { await Task.Run(() => chat.LoadEarlierAsync(pd)); }
        catch (Exception ex) when (ChatConnection.IsExpected(ex)) { if (_pd == pd) Error = ex.Message; }
    }
}
