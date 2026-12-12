using System.Collections.ObjectModel;
using Snow.App;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed record NotificationRow(AppNotification Note, bool IsNew)
{
    public string Title => Note.Title;
    public string Body => Note.Body;
    public string Time => Note.At.Date == DateTime.Today ? Note.At.ToString("HH:mm", CultureInfo.CurrentCulture) : Note.At.ToString("MMM d", CultureInfo.CurrentCulture);
    public bool IsFriends => Note.Kind == NotificationKind.Friends;
    public bool IsDownloads => Note.Kind == NotificationKind.Downloads;
    public bool IsUpdates => Note.Kind is NotificationKind.Updates or NotificationKind.Kicks;
}

public sealed class NotificationsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private DateTime _seen = DateTime.MinValue;

    public NotificationsViewModel(AppHost host)
    {
        _host = host;
        host.NotificationAdded += n => { if (n.Kind != NotificationKind.Messages) Rebuild(); };
        ClearCommand = new Command(() => { _cleared = DateTime.Now; Rebuild(); });
    }

    private DateTime _cleared = DateTime.MinValue;

    private IEnumerable<AppNotification> Listed => _host.Notifications.Where(n => n.At > _cleared);

    public ObservableCollection<NotificationRow> Items { get; } = new();
    public bool IsEmpty => Items.Count == 0;
    public int Unseen => Listed.Count(n => n.At > _seen);
    public bool HasUnseen => Unseen > 0;
    public Command ClearCommand { get; }

    public void Opened()
    {
        Rebuild();
        _seen = DateTime.Now;
        OnPropertyChanged(nameof(Unseen));
        OnPropertyChanged(nameof(HasUnseen));
    }

    public void Rebuild()
    {
        Items.Clear();
        foreach (var n in Listed) Items.Add(new NotificationRow(n, n.At > _seen));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Unseen));
        OnPropertyChanged(nameof(HasUnseen));
    }
}
