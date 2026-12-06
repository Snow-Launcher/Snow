using Avalonia.Controls;
using Avalonia.Threading;

namespace Snow.Gui.Views;

public partial class LogsView : UserControl
{
    public LogsView()
    {
        InitializeComponent();
        LogText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Dispatcher.UIThread.Post(() => LogText.CaretIndex = LogText.Text?.Length ?? 0, DispatcherPriority.Background);
        };
    }
}
