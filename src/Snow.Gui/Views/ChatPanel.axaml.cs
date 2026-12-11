using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class ChatPanel : UserControl
{
    private const double NearEnd = 8;
    private ChatViewModel? _chat;
    private bool _atEnd = true;

    public ChatPanel()
    {
        InitializeComponent();
        Input.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_chat is not null) _chat.Opened -= OnOpened;
        _chat = DataContext as ChatViewModel;
        if (_chat is not null) _chat.Opened += OnOpened;
    }

    private void OnOpened()
    {
        _atEnd = true;
        Dispatcher.UIThread.Post(() =>
        {
            Scroller.ScrollToEnd();
            Input.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _chat?.CloseCommand.Execute(null);
            return;
        }
        if (e.Key is not Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        e.Handled = true;
        _atEnd = true;
        _chat?.SendCommand.Execute(null);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0)
        {
            _atEnd = Scroller.Offset.Y >= Scroller.Extent.Height - Scroller.Viewport.Height - NearEnd;
            return;
        }
        if (_atEnd) Scroller.ScrollToEnd();
        else if (e.ExtentDelta.Y > 0 && Scroller.Offset.Y < NearEnd) Scroller.Offset = Scroller.Offset.WithY(Scroller.Offset.Y + e.ExtentDelta.Y);
    }
}
