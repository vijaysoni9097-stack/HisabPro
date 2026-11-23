using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace HisabPro.Desktop.Controls;

public sealed class GalleryImage : Grid
{
    public static readonly StyledProperty<byte[]?> DataProperty =
        AvaloniaProperty.Register<GalleryImage, byte[]?>(nameof(Data));
    public static readonly StyledProperty<string> InitialProperty =
        AvaloniaProperty.Register<GalleryImage, string>(nameof(Initial), "H");
    public byte[]? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public string Initial { get => GetValue(InitialProperty); set => SetValue(InitialProperty, value); }
    private readonly Image image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(14) };
    private readonly TextBlock placeholder = new()
    {
        FontSize = 64, FontWeight = FontWeight.Light, Foreground = SolidColorBrush.Parse("#A9C5BF"),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
    };
    private Bitmap? bitmap;
    private bool attached;

    public GalleryImage()
    {
        Background = SolidColorBrush.Parse("#F1F6F4");
        Children.Add(placeholder);
        Children.Add(image);
        AttachedToVisualTree += (_, _) => { attached = true; UpdateImage(); };
        DetachedFromVisualTree += (_, _) => { attached = false; ClearImage(); };
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataProperty && attached) UpdateImage();
        if (change.Property == InitialProperty) placeholder.Text = Initial;
    }
    private void ClearImage()
    {
        image.Source = null;
        bitmap?.Dispose();
        bitmap = null;
    }
    private void UpdateImage()
    {
        ClearImage();
        placeholder.Text = Initial;
        placeholder.IsVisible = true;
        if (Data is not { Length: > 0 } bytes) return;
        try
        {
            using var stream = new MemoryStream(bytes);
            bitmap = Bitmap.DecodeToWidth(stream, 1000);
            image.Source = bitmap;
            placeholder.IsVisible = false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A damaged optional image must not prevent browsing the rest of the catalog.
        }
    }
}
