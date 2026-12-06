using Avalonia.Media.Imaging;
using Snow.Gui.Services;

namespace Snow.Gui.ViewModels;

public sealed class AvatarView(AvatarStore store, string key, string name, string? eaUrl, string? gravatarMd5,
    Func<Task<string?>>? findGravatar = null, Func<Task<string?>>? findEaUrl = null) : ObservableObject
{
    private static readonly string[] Colors = { "#3A5A86", "#7A4E2E", "#4E6B3A", "#6B3A6B", "#2E6B6B", "#86503A" };

    private Bitmap? _image;
    private bool _started;

    public string Initial => name.Length > 0 ? name[..1].ToUpperInvariant() : "?";

    public string Color => Colors[(int)((uint)name.Aggregate(17, (h, c) => h * 31 + c) % Colors.Length)];

    public Bitmap? Image { get => _image; private set { if (Set(ref _image, value)) OnPropertyChanged(nameof(HasImage)); } }
    public bool HasImage => Image is not null;

    public void Load()
    {
        if (_started) return;
        _started = true;
        UiTask.Run(LoadAsync());
    }

    private async Task LoadAsync()
    {
        if (store.IsKept(key))
        {
            Image = await store.GetAsync(key, null, null);
            if (await store.RefreshIfOldAsync(key, eaUrl, gravatarMd5, findGravatar, findEaUrl) is { } fresh) Image = fresh;
            return;
        }
        Image = await store.GetAsync(key, eaUrl, gravatarMd5, findGravatar, findEaUrl);
    }
}
