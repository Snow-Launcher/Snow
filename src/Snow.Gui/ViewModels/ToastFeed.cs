using System.Collections.ObjectModel;
using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class ToastFeed : ObservableObject
{
    private const int Shown = 3;
    private readonly AppHost _host;
    private readonly LibraryViewModel _library;
    private readonly FriendsViewModel _friends;
    private readonly JoinStatusViewModel _join;
    private readonly MapArtStore _maps;
    private readonly ServerListCache _servers;
    private readonly AppNavigation _navigation;
    private readonly Notifications _notifications;
    private readonly Dictionary<string, string?> _playing = new(StringComparer.OrdinalIgnoreCase);
    private readonly SnowUpdatesViewModel _snowUpdates;
    private readonly ChatViewModel _chat;

    public ToastFeed(GuiReporter reporter, AppHost host, LibraryViewModel library, FriendsViewModel friends, JoinStatusViewModel join,
        MapArtStore maps, ServerListCache servers, AppNavigation navigation, Notifications notifications, SnowUpdatesViewModel snowUpdates, ChatViewModel chat)
    {
        _chat = chat;
        _snowUpdates = snowUpdates;
        _notifications = notifications;
        _host = host;
        _library = library;
        _friends = friends;
        _join = join;
        _maps = maps;
        _servers = servers;
        _navigation = navigation;
        reporter.Said += Show;
        host.NotificationAdded += OnNotification;
        host.Changed += OnPlayChanged;
    }

    public ObservableCollection<ToastViewModel> Toasts { get; } = new();
    public bool HasToasts => Toasts.Count > 0;

    public void Show(StatusMessage message)
    {
        if (_join.IsVisible && !message.Warning) return;
        Add(new ToastViewModel(message.Warning ? ToastKind.Warning : ToastKind.Info, message.Text, Remove));
    }

    private void OnNotification(AppNotification note)
    {
        if (!_notifications.Enabled(note.Kind)) return;
        switch (note.Kind)
        {
            case NotificationKind.Friends:
                ShowFriend(note);
                break;
            case NotificationKind.Messages:
                ShowMessage(note);
                break;
            case NotificationKind.Downloads:
                ShowDownload(note);
                break;
            case NotificationKind.Kicks:
                Add(new ToastViewModel(ToastKind.Warning, note.Title, Remove, note.Body, stays: true));
                break;
            case NotificationKind.Updates when note.Title.StartsWith("Snow ", StringComparison.Ordinal):
                Add(new ToastViewModel(ToastKind.Download, note.Title, Remove, note.Body,
                    actionText: note.Body == SelfUpdate.UpdatedItself ? "Restart" : "Update", action: () => _snowUpdates.ActionCommand.Execute(null), stays: true));
                break;
            default:
                Add(new ToastViewModel(ToastKind.Info, note.Title, Remove, note.Body));
                break;
        }
    }

    private void ShowFriend(AppNotification note)
    {
        var row = note.Subject is { } pd ? _friends.RowFor(pd) : null;
        var name = row?.Player.DisplayName ?? note.Title;
        Add(new ToastViewModel(ToastKind.Friend, name, Remove, note.Body, "Now playing",
            row is { CanJoin: true } ? "Join" : null, row is { CanJoin: true } ? () => row.Join.Execute(null) : null, row?.Avatar));
    }

    private void ShowMessage(AppNotification note)
    {
        if (note.Subject is not { } pd || _chat.Shows(pd)) return;
        foreach (var earlier in Toasts.Where(t => t.Subject == pd).ToList()) Remove(earlier);
        Add(new ToastViewModel(ToastKind.Friend, note.Title, Remove, note.Body, "Message", "Reply", () => _navigation.ShowChat(pd, note.Title),
            _friends.RowFor(pd)?.Avatar) { Subject = pd });
    }

    private void ShowDownload(AppNotification note)
    {
        var tile = note.Subject is { } game ? _library.TileFor(game) : null;
        if (note.Title.EndsWith(" failed", StringComparison.Ordinal))
        {
            Add(new ToastViewModel(ToastKind.Warning, note.Title, Remove, note.Body, actionText: "Downloads", action: () => _navigation.ShowPage(Page.Downloads)));
            return;
        }
        var play = tile is { IsInstalled: true, PlayCommand: { } command } ? command : null;
        Add(new ToastViewModel(ToastKind.Download, note.Title, Remove, note.Body, actionText: play is null ? null : "Play",
            action: play is null ? null : () => play.Execute(null)));
    }

    private void OnPlayChanged()
    {
        var sessions = _host.Sessions;
        foreach (var gone in _playing.Keys.Where(id => sessions.All(s => s.Game.Id != id)).ToList()) _playing.Remove(gone);
        foreach (var session in sessions)
        {
            var id = session.Game.Id;
            var server = session.Server?.Server;
            var tile = _library.TileFor(id) ?? (id == "vu" ? _library.TileFor("bf3") : null);
            var name = id == "vu" ? "Venice Unleashed" : LibraryViewModel.CleanName(session.Game.DisplayName);
            if (!_playing.TryGetValue(id, out var before))
            {
                _playing[id] = server;
                var toast = new ToastViewModel(ToastKind.Game, name, Remove, label: session.FoundRunning ? "Playing" : "Starting");
                toast.SetImage(tile?.Cover);
                Add(toast);
                continue;
            }
            if (server is null || string.Equals(before, server, StringComparison.OrdinalIgnoreCase)) continue;
            var live = session.Server is { } play ? _servers.TryFind(play.Game, play.Server) : null;
            if ((session.Server?.ServerName ?? live?.Name) is not { Length: > 0 } title) continue;
            _playing[id] = server;
            if (_join.IsVisible) continue;
            var line = live is null ? name : string.Join(" · ", new[] { name, live.MapLabel ?? live.Map, $"{live.Players}/{live.MaxPlayers}" }.Where(s => !string.IsNullOrEmpty(s)));
            var joined = new ToastViewModel(ToastKind.Join, title, Remove, line, "Joined");
            joined.SetImage(tile?.Cover);
            if (live?.Map is { } map) UiTask.Run(joined.LoadImageAsync(_maps.GetAsync(live.Game, map), isMap: true));
            Add(joined);
        }
    }

    private void Add(ToastViewModel toast)
    {
        if (Toasts.FirstOrDefault(t => t.Title == toast.Title && t.Line == toast.Line) is { } same) Remove(same);
        Toasts.Add(toast);
        while (Toasts.Count > Shown && Toasts.FirstOrDefault(t => !t.Stays) is { } oldest) Remove(oldest);
        OnPropertyChanged(nameof(HasToasts));
    }

    private void Remove(ToastViewModel toast)
    {
        toast.Stop();
        if (Toasts.Remove(toast)) OnPropertyChanged(nameof(HasToasts));
    }
}
