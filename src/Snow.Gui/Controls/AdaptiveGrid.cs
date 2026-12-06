using Avalonia;
using Avalonia.Controls;

namespace Snow.Gui.Controls;

public sealed class AdaptiveGrid : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty = AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(MinItemWidth), 180);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(Spacing), 24);
    public static readonly StyledProperty<bool> FillProperty = AvaloniaProperty.Register<AdaptiveGrid, bool>(nameof(Fill));
    public static readonly StyledProperty<double> RowSpacingProperty = AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(RowSpacing), double.NaN);
    public static readonly StyledProperty<bool> StretchRowsProperty = AvaloniaProperty.Register<AdaptiveGrid, bool>(nameof(StretchRows));

    static AdaptiveGrid() => AffectsMeasure<AdaptiveGrid>(MinItemWidthProperty, SpacingProperty, FillProperty, RowSpacingProperty, StretchRowsProperty);

    public bool StretchRows { get => GetValue(StretchRowsProperty); set => SetValue(StretchRowsProperty, value); }

    public double RowSpacing { get => GetValue(RowSpacingProperty); set => SetValue(RowSpacingProperty, value); }

    private double RowGap => double.IsNaN(RowSpacing) ? Spacing : RowSpacing;

    public bool Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public double MinItemWidth { get => GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private int Columns(double width)
    {
        var fit = Math.Max(1, (int)((width + Spacing) / (MinItemWidth + Spacing)));
        return Fill ? Math.Max(1, Math.Min(fit, Visible.Count)) : fit;
    }

    private List<Control> Visible => Children.Where(c => c.IsVisible).ToList();

    private double ItemWidth(double width, int columns) => (width - Spacing * (columns - 1)) / columns;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 1200 : availableSize.Width;
        var columns = Columns(width);
        var itemWidth = ItemWidth(width, columns);
        double height = 0, rowHeight = 0;
        var visible = Visible;
        foreach (var hidden in Children.Where(c => !c.IsVisible)) hidden.Measure(default);
        for (var i = 0; i < visible.Count; i++)
        {
            visible[i].Measure(new Size(itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, visible[i].DesiredSize.Height);
            if (i % columns == columns - 1 || i == visible.Count - 1)
            {
                height += rowHeight + (i == visible.Count - 1 ? 0 : RowGap);
                rowHeight = 0;
            }
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var itemWidth = ItemWidth(finalSize.Width, columns);
        double y = 0, rowHeight = 0;
        var visible = Visible;
        for (var i = 0; i < visible.Count; i++)
        {
            var column = i % columns;
            var child = visible[i];
            var height = StretchRows ? visible.Skip(i - column).Take(columns).Max(c => c.DesiredSize.Height) : child.DesiredSize.Height;
            child.Arrange(new Rect(column * (itemWidth + Spacing), y, itemWidth, height));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (column == columns - 1) { y += rowHeight + RowGap; rowHeight = 0; }
        }
        return finalSize;
    }
}
