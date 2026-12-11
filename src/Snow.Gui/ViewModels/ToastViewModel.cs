using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Snow.Gui.ViewModels;

public enum ToastKind { Info, Warning, Download, Game, Join, Friend }

public sealed class ToastViewModel : ObservableObject
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);
    private readonly DispatcherTimer _timer;
    private readonly TimeSpan _total;
    private readonly Action<ToastViewModel> _remove;
    private TimeSpan _shown;
    private Bitmap? _image;

    public ToastViewModel(ToastKind kind, string title, Action<ToastViewModel> remove, string? line = null, string? label = null,
        string? actionText = null, Action? action = null, AvatarView? avatar = null, bool stays = false)
    {
        Kind = kind;
        Title = title;
        Line = line ?? "";
        Label = (label ?? "").ToUpperInvariant();
        Avatar = avatar;
        _remove = remove;
        ActionText = actionText ?? "";
        ActionCommand = new Command(() => { action?.Invoke(); remove(this); });
        CloseCommand = new Command(() => remove(this));
        _total = kind switch
        {
            ToastKind.Info => TimeSpan.FromSeconds(5),
            ToastKind.Warning => TimeSpan.FromSeconds(10),
            _ => TimeSpan.FromSeconds(7),
        };
        _timer = new DispatcherTimer { Interval = Tick };
        _timer.Tick += (_, _) =>
        {
            _shown += Tick;
            OnPropertyChanged(nameof(Left));
            if (_shown >= _total) _remove(this);
        };
        Stays = stays;
        if (!stays) _timer.Start();
    }

    public bool Stays { get; }

    public string? Subject { get; init; }

    public ToastKind Kind { get; }
    public string Title { get; }
    public string Line { get; }
    public string Label { get; }
    public AvatarView? Avatar { get; }
    public string ActionText { get; }
    public Command ActionCommand { get; }
    public Command CloseCommand { get; }

    public bool HasLine => Line.Length > 0;
    public bool HasLabel => Label.Length > 0;
    public bool HasAction => ActionText.Length > 0;
    public bool HasRichAction => HasAction && IsRich;
    public bool HasPlainAction => HasAction && !IsRich;
    public bool HasAvatar => Avatar is not null;
    public bool NoAvatar => IsFriend && Avatar is null;
    public bool NoImage => ShowsCover && !HasImage;
    public bool IsRich => Kind is ToastKind.Game or ToastKind.Join or ToastKind.Friend;
    public bool IsPlain => !IsRich;
    public bool IsWarning => Kind == ToastKind.Warning;
    public bool IsDownload => Kind == ToastKind.Download;
    public bool IsInfo => Kind == ToastKind.Info;
    public bool IsFriend => Kind == ToastKind.Friend;
    public bool ShowsCover => Kind == ToastKind.Game || (Kind == ToastKind.Join && !ImageIsMap);
    public bool ImageIsMap { get; private set; }
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";
    public double Left => Math.Max(0, 1 - _shown / _total);

    public Bitmap? Image { get => _image; private set { if (Set(ref _image, value)) { OnPropertyChanged(nameof(HasImage)); OnPropertyChanged(nameof(NoImage)); } } }
    public bool HasImage => Image is not null;

    public void SetImage(Bitmap? image, bool isMap = false)
    {
        if (image is null) return;
        ImageIsMap = isMap;
        OnPropertyChanged(nameof(ImageIsMap));
        OnPropertyChanged(nameof(ShowsCover));
        OnPropertyChanged(nameof(NoImage));
        Image = image;
    }

    public async Task LoadImageAsync(Task<Bitmap?> image, bool isMap = false)
    {
        try { var bitmap = await image; Dispatcher.UIThread.Post(() => SetImage(bitmap, isMap)); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or HttpRequestException or TaskCanceledException) { }
    }

    public void Pause() => _timer.Stop();
    public void Resume() { if (!Stays) _timer.Start(); }
    public void Stop() => _timer.Stop();
}
