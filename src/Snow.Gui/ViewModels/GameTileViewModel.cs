using Avalonia.Media.Imaging;
using Snow.Core.Game;

namespace Snow.Gui.ViewModels;

public sealed class GameTileViewModel : ObservableObject
{
    private Bitmap? _cover;
    private bool _hasUpdate;

    public GameTileViewModel(string name, string slug, GameProfile? profile, GameInstall? install)
    {
        Name = name;
        Slug = slug;
        Profile = profile;
        Install = install;
    }

    public string Name { get; }

    public IReadOnlyList<Services.GameOwner> Owners { get; set; } = [];

    public string StoreName { get; init; } = "";

    public Command? PlayCommand { get; set; }

    public Command? AddCommand { get; set; }

    public Snow.Content.Library.VaultGame? CatalogGame { get; init; }

    public bool IsCatalog => CatalogGame is not null;

    private bool _isAdding;

    public bool IsAdding
    {
        get => _isAdding;
        set
        {
            if (!Set(ref _isAdding, value)) return;
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(ShowAdd));
        }
    }

    public bool ShowAdd => IsCatalog && !IsAdding;

    public string Slug { get; }

    public GameProfile? Profile { get; }

    public GameInstall? Install { get; }

    public bool IsInstalled => Install is not null;

    public bool HasSameInstall(GameTileViewModel other) =>
        Install?.InstallDir == other.Install?.InstallDir && Install?.UpdateUnfinished == other.Install?.UpdateUnfinished
        && Install?.NeedsSetup == other.Install?.NeedsSetup;

    public bool IsDimmed => !IsInstalled;

    public bool IsEaPlay { get; init; }

    public bool IsEaPlayTrial { get; init; }

    public bool HasEaPlayLabel => IsEaPlay || IsEaPlayTrial;

    public string EaPlayLabel => IsEaPlayTrial ? Snow.App.EaPlayAccess.TrialTag : Snow.App.EaPlayAccess.Tag;

    public string EaPlayTip => IsEaPlayTrial ? "A trial from EA Play with limited play time, not the full game" : "Included with your EA Play membership";

    public DateTimeOffset? EaPlayUntil { get; init; }

    public bool EaPlayEnded => IsEaPlay && Snow.App.EaPlayAccess.Ended(EaPlayUntil, DateTimeOffset.UtcNow);

    public bool ShowInstall => !IsInstalled && !EaPlayEnded && !IsCatalog;

    public Bitmap? Cover
    {
        get => _cover;
        set
        {
            if (Set(ref _cover, value)) OnPropertyChanged(nameof(HasNoCover));
        }
    }

    public bool HasNoCover => Cover is null;

    public bool HasUpdate
    {
        get => _hasUpdate;
        set
        {
            if (!Set(ref _hasUpdate, value)) return;
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(IsStatusPlain));
        }
    }

    private bool _isPlaying;
    private bool _playingVu;

    public bool PlayingVu
    {
        get => _playingVu;
        set { if (Set(ref _playingVu, value)) OnPropertyChanged(nameof(Status)); }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (!Set(ref _isPlaying, value)) return;
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(IsStatusPlain));
            OnPropertyChanged(nameof(ShowPlay));
        }
    }

    public bool ShowPlay => IsInstalled && !IsPlaying && !EaPlayEnded;

    public string Status => IsCatalog ? (IsAdding ? "Adding ..." : "Not in your library") : IsPlaying ? (PlayingVu ? "Playing VU" : "Playing") : EaPlayEnded ? Snow.App.EaPlayAccess.EndedStatus : Install?.UpdateUnfinished == true ? "Update didn't finish" : Install?.NeedsSetup == true ? "Needs setup" : HasUpdate ? "Update available" : IsInstalled ? "Ready" : "Not installed";

    public bool IsStatusPlain => IsPlaying || (!HasUpdate && !EaPlayEnded);
}
