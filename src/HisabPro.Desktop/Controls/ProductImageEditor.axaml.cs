using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class ProductImageEditor : UserControl
{
    private ProductImageViewModel? model;
    private Bitmap? preview;

    public ProductImageEditor()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => BindModel();
        AttachedToVisualTree += (_, _) => BindModel();
        DetachedFromVisualTree += (_, _) =>
        {
            if (model is not null) model.PropertyChanged -= ImageChanged;
            model = null;
            ClearPreview();
        };
    }

    private void BindModel()
    {
        if (model is not null) model.PropertyChanged -= ImageChanged;
        model = DataContext as ProductImageViewModel;
        if (model is not null) model.PropertyChanged += ImageChanged;
        UpdatePreview();
    }

    private void ImageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProductImageViewModel.Data)) UpdatePreview();
    }

    private void ClearPreview()
    {
        PreviewImage.Source = null;
        preview?.Dispose();
        preview = null;
    }

    private void UpdatePreview()
    {
        ClearPreview();
        if (model?.Data is not { } data) return;
        try
        {
            using var stream = new MemoryStream(data);
            preview = new Bitmap(stream);
            PreviewImage.Source = preview;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            model.ErrorMessage = "Could not display this image. Choose a JPG or PNG to replace it.";
        }
    }

    private async void ChooseImage(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ProductImageViewModel target || target.IsBusy) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage?.CanOpen != true)
        {
            target.ErrorMessage = "The image picker is not available on this device.";
            return;
        }
        target.IsBusy = true;
        target.ErrorMessage = string.Empty;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a product image", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Product images")
                {
                    Patterns = ["*.jpg", "*.jpeg", "*.png"],
                    MimeTypes = ["image/jpeg", "image/png"],
                    AppleUniformTypeIdentifiers = ["public.jpeg", "public.png"]
                }]
            });
            using var file = files.FirstOrDefault();
            if (file is null || !ReferenceEquals(DataContext, target) || !IsEffectivelyEnabled) return;
            await using var input = await file.OpenReadAsync();
            using var source = new MemoryStream();
            var buffer = new byte[81920];
            int count;
            while ((count = await input.ReadAsync(buffer)) > 0)
            {
                if (source.Length + count > 10 * 1024 * 1024)
                    throw new InvalidDataException("Choose an image smaller than 10 MB.");
                source.Write(buffer, 0, count);
            }
            source.Position = 0;
            var data = NormalizeImage(source);
            if (ReferenceEquals(DataContext, target) && IsEffectivelyEnabled) target.SetImage(data);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            target.ErrorMessage = exception is InvalidDataException ? exception.Message
                : "Could not open this image. Choose a valid JPG or PNG and try again.";
        }
        finally { target.IsBusy = false; }
    }

    public static byte[] NormalizeImage(Stream source)
    {
        // Re-encode the selected file, retaining no dependency on its original path.
        using var decoded = Bitmap.DecodeToWidth(source, 1024, BitmapInterpolationMode.HighQuality);
        var scale = Math.Min(1d, 1024d / decoded.PixelSize.Height);
        while (true)
        {
            using var scaled = decoded.CreateScaledBitmap(new PixelSize(
                Math.Max(1, (int)(decoded.PixelSize.Width * scale)),
                Math.Max(1, (int)(decoded.PixelSize.Height * scale))), BitmapInterpolationMode.HighQuality);
            using var output = new MemoryStream();
            scaled.Save(output);
            if (output.Length <= ProductImageViewModel.MaxStoredBytes) return output.ToArray();
            scale *= 0.7;
        }
    }
}
