using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Snow.Gui.Controls;

public sealed class CaptionButtonStrip : StackPanel
{
    public static readonly AttachedProperty<double> CoveredWidthProperty =
        AvaloniaProperty.RegisterAttached<CaptionButtonStrip, TopLevel, double>("CoveredWidth");

    private TopLevel? _owner;

    public static double GetCoveredWidth(TopLevel topLevel) => topLevel.GetValue(CoveredWidthProperty);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _owner = TopLevel.GetTopLevel(this) ?? WindowBelowFrame();
        Report();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _owner?.SetValue(CoveredWidthProperty, 0d);
        _owner = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty || change.Property == IsVisibleProperty) Report();
    }

    private TopLevel? WindowBelowFrame()
    {
        Visual root = this;
        while (root.GetVisualParent() is { } parent) root = parent;
        return root.GetVisualDescendants().OfType<TopLevel>().FirstOrDefault();
    }

    private void Report() => _owner?.SetValue(CoveredWidthProperty, IsVisible ? Bounds.Width + Margin.Right : 0d);
}
