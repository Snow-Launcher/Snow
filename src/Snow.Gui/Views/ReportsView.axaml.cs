using Avalonia.Controls;
using Avalonia.Input;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Views;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    private void OnReportTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ReportRowViewModel row }) row.Select.Execute(null);
    }
}
