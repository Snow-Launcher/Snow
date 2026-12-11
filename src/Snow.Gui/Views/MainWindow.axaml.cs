using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using Snow.Gui.Controls;
using Snow.Gui.Services;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var ui = App.Services.GetRequiredService<AppUi>();
        ui.PickFolder = PickFolderAsync;
        ui.PickFile = PickFileAsync;
        ui.Copy = async text => { if (Clipboard is { } clipboard) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text); };
        PlaceTitleControls();
        App.Services.GetRequiredService<Snow.App.Notifications>().ShownInApp = () => _active;
        Activated += (_, _) => SetActive(true);
        Deactivated += (_, _) => SetActive(false);
    }

    private const double RoomForFriends = 1184;

    private volatile bool _active;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (DataContext is MainViewModel vm) vm.IsNarrow = e.NewSize.Width < RoomForFriends;
    }

    private void SetActive(bool active)
    {
        _active = active;
        if (DataContext is not MainViewModel vm) return;
        vm.Chat.WindowActive = active;
        if (active && vm.ShowFriends) vm.Friends.Freshen();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm)
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.HasInstallDialog) && vm.HasInstallDialog) ClosePanels();
                if (args.PropertyName != nameof(MainViewModel.HasDialog) || !vm.HasDialog) return;
                ClosePanels();
                if (vm.Dialog?.HasField == true)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => DialogField?.Focus(), Avalonia.Threading.DispatcherPriority.Input);
            };
    }

    private void OnToastPointerEntered(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is ToastViewModel toast) toast.Pause();
    }

    private void OnToastPointerExited(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is ToastViewModel toast) toast.Resume();
    }

    private void ClosePanels()
    {
        BellButton?.Flyout?.Hide();
        AccountButton?.Flyout?.Hide();
    }

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExtendedIntoWindowDecorationsProperty || change.Property == CaptionButtonStrip.CoveredWidthProperty) PlaceTitleControls();
    }

    private void PlaceTitleControls()
    {
        if (TitleControls is null) return;
        var buttons = IsExtendedIntoWindowDecorations ? CaptionButtonStrip.GetCoveredWidth(this) : 0;
        TitleControls.Margin = new Avalonia.Thickness(0, 0, buttons + 8, 0);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        (DataContext as MainViewModel)?.WindowOpened();
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickFileAsync(string title)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private void OnNotificationsOpened(object? sender, EventArgs e) => (DataContext as MainViewModel)?.Notifications.Opened();

    private void OnAccountOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm) UiTask.Run(vm.RefreshServerAsync());
    }

    private void OnAccountMenuClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (e.Source is Button) Avalonia.Threading.Dispatcher.UIThread.Post(() => AccountButton?.Flyout?.Hide());
    }

    private void OnDialogBackdrop(object? sender, PointerPressedEventArgs e) =>
        (DataContext as MainViewModel)?.Dialog?.DismissCommand.Execute(null);

    private void OnCoopDialogBackdrop(object? sender, PointerPressedEventArgs e) =>
        (DataContext as MainViewModel)?.CoopDialog?.CancelCommand.Execute(null);

    private void OnInstallDialogBackdrop(object? sender, PointerPressedEventArgs e) =>
        (DataContext as MainViewModel)?.InstallDialog?.CancelCommand.Execute(null);
}
