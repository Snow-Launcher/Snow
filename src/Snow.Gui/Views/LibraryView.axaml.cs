using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class LibraryView : UserControl
{
    public LibraryView() => InitializeComponent();

    private void OnTileTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (sender is Control { DataContext: GameTileViewModel tile } && DataContext is LibraryViewModel library) library.Open(tile);
    }
}
