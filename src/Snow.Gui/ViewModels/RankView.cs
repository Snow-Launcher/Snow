using Avalonia.Media.Imaging;

namespace Snow.Gui.ViewModels;

public sealed class RankView(int rank) : ObservableObject
{
    private Bitmap? _image;

    public int Rank => rank;
    public string Tip => $"Rank {rank}";
    public Bitmap? Image { get => _image; set => Set(ref _image, value); }
}
