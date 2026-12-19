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

    private void OnPlayerRowLoaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => PlayerRowMenu.ShowIfSearched(sender);

    private void OnPlayerRowEntered(object? sender, Avalonia.Input.PointerEventArgs e) => PlayerRowMenu.LoadAvatarOnHover(sender);
}
