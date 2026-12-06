using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Snow.Gui.Views;

public partial class FriendsPanel : UserControl
{
    public FriendsPanel() => InitializeComponent();

    private void OnFriendMenuClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button || (sender as Control)?.FindLogicalAncestorOfType<Avalonia.Controls.Primitives.Popup>() is not { } popup) return;
        var leavePanel = (sender as Control)?.DataContext is Snow.Gui.ViewModels.FriendRow row && button.Command == row.OpenEaProfile;
        var panel = leavePanel ? popup.FindLogicalAncestorOfType<Avalonia.Controls.Primitives.Popup>() : null;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            popup.IsOpen = false;
            if (panel is not null) panel.IsOpen = false;
        });
    }
}
