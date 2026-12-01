using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class RoomVisualizerWindow : Window
{
    private RoomVisualizerViewModel model => (RoomVisualizerViewModel)DataContext!;
    private bool importing;
    public RoomVisualizerWindow() => InitializeComponent();
    public RoomVisualizerWindow(RoomVisualizerViewModel model) : this()
    {
        DataContext = model;
        model.PropertyChanged += ModelChanged;
        Canvas.SurfaceEdited += model.SetEditedSurface;
        Opened += async (_, _) => { await model.LoadProductAsync(); RefreshCanvas(); };
        Closed += (_, _) => { model.PropertyChanged -= ModelChanged; model.Dispose(); Canvas.Dispose(); };
    }
    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(model.DisplayPng) or nameof(model.Surface) or nameof(model.EditMode) or nameof(model.ShowBefore) or nameof(model.IsBusy)) RefreshCanvas();
    }
    private void RefreshCanvas() => Canvas.SetState(model.DisplayPng, model.Surface, model.EditMode, !model.ShowBefore && !model.IsBusy);
    private void CloseWindow(object? sender, RoutedEventArgs args) => Close();
    private async void ImportRoom(object? sender, RoutedEventArgs args) => await ImportAsync(false);
    private async void ImportSwatch(object? sender, RoutedEventArgs args) => await ImportAsync(true);
    private async Task ImportAsync(bool swatch)
    {
        if (importing || model.IsBusy) return;
        importing = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = swatch ? "Choose a flat tile or flooring swatch" : "Choose the customer's room photo", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("JPG or PNG") { Patterns = ["*.jpg", "*.jpeg", "*.png"], MimeTypes = ["image/jpeg", "image/png"], AppleUniformTypeIdentifiers = ["public.jpeg", "public.png"] }]
            });
            using var file = files.FirstOrDefault(); if (file is null || !IsVisible) return;
            await using var input = await file.OpenReadAsync();
            using var buffer = new MemoryStream(); var chunk = new byte[81920]; int count;
            while ((count = await input.ReadAsync(chunk)) > 0)
            {
                if (buffer.Length + count > 10 * 1024 * 1024) throw new InvalidDataException("Choose an image smaller than 10 MB.");
                buffer.Write(chunk, 0, count);
            }
            if (!IsVisible) return;
            if (swatch) await model.ImportSwatchAsync(buffer.ToArray()); else await model.ImportRoomAsync(buffer.ToArray());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (IsVisible) model.ErrorMessage = e is InvalidDataException ? e.Message : "Could not import the photo. Choose a valid JPG or PNG.";
        }
        finally { importing = false; }
    }
    private async void ExportPreview(object? sender, RoutedEventArgs args)
    {
        if (!model.CanExport || model.PreviewPng is not { } bytes) return;
        var sku = string.Concat((model.SelectedProduct?.Sku ?? "product").Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_'));
        try
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export room preview", SuggestedFileName = $"room-preview-{sku}.png", DefaultExtension = "png", ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType("PNG image") { Patterns = ["*.png"], MimeTypes = ["image/png"], AppleUniformTypeIdentifiers = ["public.png"] }]
            });
            if (file is null) return;
            await using var output = await file.OpenWriteAsync();
            if (output.CanSeek) output.SetLength(0);
            await output.WriteAsync(bytes);
            if (IsVisible) model.StatusMessage = "Preview exported. Confirm the selected product against a physical sample.";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible) model.ErrorMessage = "Could not save the preview. Choose a writable folder and try again."; }
    }
}
