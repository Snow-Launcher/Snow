using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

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

    private void OnFriendMenuClick(object? sender, RoutedEventArgs e) => PlayerRowMenu.CloseAfterClick(sender, e);
}
