using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Snow.Gui.Views;

public partial class FriendsPanel : UserControl
{
    public FriendsPanel() => InitializeComponent();

    private void OnFriendContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Panel row || row.Children.OfType<Button>().FirstOrDefault(b => b.Flyout is not null)?.Flyout is not { } menu) return;
        menu.ShowAt(row);
        e.Handled = true;
    }

    private void OnFriendMenuClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button || (sender as Control)?.FindLogicalAncestorOfType<Avalonia.Controls.Primitives.Popup>() is not { } popup) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => popup.IsOpen = false);
    }
}
