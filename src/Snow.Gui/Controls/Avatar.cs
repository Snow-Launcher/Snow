using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Controls;

public sealed class Avatar : Border
{
    public static readonly StyledProperty<AvatarView?> SourceProperty = AvaloniaProperty.Register<Avatar, AvatarView?>(nameof(Source));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Avatar, double>(nameof(Size), 32);

    private readonly TextBlock _initial = new() { Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };

    public Avatar()
    {
        ClipToBounds = true;
        Child = new Panel { Children = { _initial, _image } };
        RenderOptions.SetBitmapInterpolationMode(_image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
    }

    public AvatarView? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SizeProperty) Layout();
        else if (change.Property == SourceProperty)
        {
            if (change.OldValue is AvatarView old) old.PropertyChanged -= OnSourceChanged;
            if (change.NewValue is AvatarView now) now.PropertyChanged += OnSourceChanged;
            Show();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Layout();
        Show();
        Source?.Load();
    }

    private void OnSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Show();

    private void Layout()
    {
        Width = Height = Size;
        CornerRadius = new CornerRadius(Size * 0.28);
        _initial.FontSize = Math.Max(10, Size * 0.4);
    }

    private void Show()
    {
        var source = Source;
        var hasImage = source?.HasImage == true;
        _initial.Text = source?.Initial ?? "";
        _initial.IsVisible = !hasImage;
        Background = hasImage ? null : Brush.Parse(source?.Color ?? "#3A5A86");
        _image.Source = source?.Image;
        _image.IsVisible = hasImage;
        if (VisualRoot is not null) source?.Load();
    }
}
