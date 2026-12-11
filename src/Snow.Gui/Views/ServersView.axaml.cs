using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Microsoft.Extensions.DependencyInjection;
using Snow.App;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class ServersView : UserControl
{
    public ServersView() => InitializeComponent();

    private static ISettingsStore Settings => App.Services.GetRequiredService<ISettingsStore>();

    private ColumnDefinition? ListColumn => Layout?.ColumnDefinitions.Count > 1 ? Layout.ColumnDefinitions[0] : null;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (Settings.Load().ServerListWidth is { } width && ListColumn is { } column)
            column.Width = new GridLength(Math.Max(width, column.MinWidth));
        FitList();
        SizeChanged += (_, _) => FitList();
    }

    private void FitList()
    {
        if (ListColumn is not { } list || Layout?.ColumnDefinitions[1] is not { } details || Bounds.Width <= 0) return;
        var room = Bounds.Width - details.MinWidth;
        if (list.Width.IsAbsolute && list.Width.Value > room)
            list.Width = new GridLength(Math.Max(list.MinWidth, room));
    }

    private void OnSplitterDragged(object? sender, Avalonia.Input.VectorEventArgs e)
    {
        if (ListColumn is not { } column) return;
        Settings.Update(s => s with { ServerListWidth = column.ActualWidth });
    }

    private void OnPlayerMenuClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button && (sender as Control)?.FindLogicalAncestorOfType<Avalonia.Controls.Primitives.Popup>() is { } popup)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => popup.IsOpen = false);
    }

    private void OnServerTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ServerItemViewModel item } && DataContext is ServersViewModel servers) servers.ShowDetailsOf(item);
    }

    private void OnPlayerContextRequested(object? sender, Avalonia.Input.ContextRequestedEventArgs e)
    {
        if (sender is not Button { Flyout: { } menu } row) return;
        menu.ShowAt(row);
        e.Handled = true;
    }

    private void OnPlayerRowEntered(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (sender is not Control { DataContext: ViewModels.PlayerRow row } control) return;
        UiTask.Run(LoadAvatarSoonAsync(control, row));
    }

    private static async Task LoadAvatarSoonAsync(Control control, ViewModels.PlayerRow row)
    {
        await Task.Delay(250);
        if (control.IsPointerOver) row.Avatar?.Load();
    }
}
