using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Snow.Gui.Views;

public partial class PlayerRowMenu : UserControl
{
    public PlayerRowMenu() => InitializeComponent();

    public static void ShowFor(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { Flyout: { } menu } row) return;
        menu.ShowAt(row);
        e.Handled = true;
    }

    public static void CloseAfterClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button && (sender as Control)?.FindLogicalAncestorOfType<Avalonia.Controls.Primitives.Popup>() is { } popup)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => popup.IsOpen = false);
    }

    private void OnClick(object? sender, RoutedEventArgs e) => CloseAfterClick(sender, e);
}
