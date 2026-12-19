using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Snow.Gui.Views;

public partial class PlayerRowMenu : UserControl
{
    public PlayerRowMenu() => InitializeComponent();

    public static void ShowIfSearched(object? sender)
    {
        if (sender is Control { DataContext: ViewModels.PlayerRow { IsSearched: true } } row)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => row.BringIntoView(), Avalonia.Threading.DispatcherPriority.Background);
    }

    public static void LoadAvatarOnHover(object? sender)
    {
        if (sender is Control { DataContext: ViewModels.PlayerRow row } control) ViewModels.UiTask.Run(LoadAvatarSoonAsync(control, row));
    }

    private static async Task LoadAvatarSoonAsync(Control control, ViewModels.PlayerRow row)
    {
        await Task.Delay(250);
        if (control.IsPointerOver) row.Avatar?.Load();
    }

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
