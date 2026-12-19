using Snow.App;

namespace Snow.Gui.ViewModels;

public sealed record PlayOption(string Label, string? Detail, bool IsDefault, Command Run);

public sealed record LanguageOption(string Locale, string Label, bool Installed, bool Downloading = false)
{
    public override string ToString() => Installed ? Label : Downloading ? $"{Label} (downloading)" : $"{Label} (download)";
}

public sealed class ServerRowViewModel(ServerRef server, bool favorite, Command join, Command? open = null) : ObservableObject
{
    private GameServer? _live;
    private bool _checked;

    public string Name => _live?.DisplayName ?? server.Name ?? server.Id;
    public bool IsFavorite => favorite;

    public string Detail => _live is { } s ? string.Join(" · ", new[] { s.ModeLabel, s.MapLabel ?? s.Map }.Where(x => !string.IsNullOrEmpty(x)))
        : _checked ? "Not listed right now: empty or offline" : "Checking ...";
    public string Players => _live is { } s ? $"{s.Players}" : "";
    public string MaxPlayers => _live is { } s ? $"/{s.MaxPlayers}" : "";
    public bool IsFull => _live is { } s && s.Players >= s.MaxPlayers;
    public bool HasPassword => _live?.Password == true;
    public string? Friend => _live is { Friends.Count: > 0 } s ? s.Friends[0] : null;
    public bool HasFriend => Friend is not null;
    private bool _joining;
    public bool IsJoining { get => _joining; set { if (Set(ref _joining, value)) { OnPropertyChanged(nameof(JoinText)); OnPropertyChanged(nameof(CanJoin)); } } }
    public bool CanJoin => !IsJoining;
    public string JoinText => IsJoining ? "Joining ..." : IsFull ? "Queue" : "Join";
    public Command JoinCommand => join;

    public Command? OpenCommand => open;
    public string Id => server.Id;

    public GameServer? Live
    {
        get => _live;
        set
        {
            _live = value;
            _checked = true;
            OnPropertyChanged(string.Empty);
        }
    }
}

public sealed class DlcRow(DlcStatus status, string name, Command install, Command uninstall) : ObservableObject
{
    private Snow.App.DownloadJob? _job;
    private Avalonia.Media.Imaging.Bitmap? _picture;

    public DlcStatus Status => status;

    public Avalonia.Media.Imaging.Bitmap? Picture
    {
        get => _picture;
        set { if (Set(ref _picture, value)) OnPropertyChanged(nameof(HasPicture)); }
    }

    public bool HasPicture => Picture is not null;
    public string Name => name;
    public bool Installed => status.Installed;
    public Command Install => install;
    public Command Uninstall => uninstall;

    public Snow.App.DownloadJob? Job
    {
        get => _job;
        set
        {
            _job = value;
            OnPropertyChanged(string.Empty);
        }
    }

    public bool InQueue => Job is not null;
    public bool ShowInstall => !Installed && !InQueue;
    public bool ShowInstalled => Installed && !InQueue;
    public bool ShowUninstall => ShowInstalled && (!status.InBase || status.HasOldCopy);
    public string InstalledText => status.HasOldCopy ? "Part of the game, old copy left" : status.InBase ? "Part of the game" : "Installed";

    public string QueueText => Job switch
    {
        { State: JobState.Paused } => "Paused",
        { State: JobState.Running, Stats: { BytesTotal: > 0 } s } => $"Downloading {100.0 * s.BytesDone / s.BytesTotal:0}%",
        { State: JobState.Running } => "Starting ...",
        { State: JobState.Queued } => "Queued",
        _ => "",
    };
}
