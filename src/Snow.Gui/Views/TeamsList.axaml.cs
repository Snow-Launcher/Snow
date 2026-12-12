using Avalonia;
using Avalonia.Controls;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class TeamsList : UserControl
{
    public static readonly StyledProperty<IEnumerable<TeamView>?> TeamsProperty =
        AvaloniaProperty.Register<TeamsList, IEnumerable<TeamView>?>(nameof(Teams));

    public static readonly StyledProperty<bool> ShowPingProperty =
        AvaloniaProperty.Register<TeamsList, bool>(nameof(ShowPing), true);

    public TeamsList() => InitializeComponent();

    public bool ShowPing
    {
        get => GetValue(ShowPingProperty);
        set => SetValue(ShowPingProperty, value);
    }

    public IEnumerable<TeamView>? Teams
    {
        get => GetValue(TeamsProperty);
        set => SetValue(TeamsProperty, value);
    }

    private void OnPlayerContextRequested(object? sender, Avalonia.Input.ContextRequestedEventArgs e) => PlayerRowMenu.ShowFor(sender, e);

    private void OnPlayerRowEntered(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (sender is not Control { DataContext: PlayerRow row } control) return;
        UiTask.Run(LoadAvatarSoonAsync(control, row));
    }

    private static async Task LoadAvatarSoonAsync(Control control, PlayerRow row)
    {
        await Task.Delay(250);
        if (control.IsPointerOver) row.Avatar?.Load();
    }
}
