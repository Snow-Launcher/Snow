using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class GameView : UserControl
{
    public GameView() => InitializeComponent();

    private void OnServerRowTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (sender is Control { DataContext: ServerRowViewModel row }) row.OpenCommand?.Execute(null);
    }

    private void OnPlayOptionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => PlayMore.Flyout?.Hide());

    private void OnBattleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ReportRowViewModel row }) row.Select.Execute(null);
    }
}
