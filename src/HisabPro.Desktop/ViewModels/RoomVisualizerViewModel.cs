using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Visualization;
using HisabPro.Desktop.Controls;
using HisabPro.Infrastructure.Visualization;

namespace HisabPro.Desktop.ViewModels;

public partial class RoomVisualizerViewModel : ObservableObject, IDisposable
{
    private readonly IRoomDetectionClient detector;
    private readonly Func<GalleryProduct, Task<byte[]?>> loadProductImage;
    private PreparedRoomImage? room;
    private RoomPixels? texture;
    private RoomSurface? detected;
    private CancellationTokenSource? detectionCancellation, renderCancellation;
    private int productVersion, renderVersion;
    private bool disposed;

    public RoomVisualizerViewModel(IReadOnlyList<GalleryProduct> products, GalleryProduct selected,
        Func<GalleryProduct, Task<byte[]?>> loadProductImage, IRoomDetectionClient? detector = null)
    {
        Products = products; this.loadProductImage = loadProductImage;
        this.detector = detector ?? new LocalRoomDetectionClient(new Progress<string>(message =>
        {
            if (!disposed && IsBusy) StatusMessage = message;
        }));
        selectedProduct = selected;
    }

    public IReadOnlyList<GalleryProduct> Products { get; }
    public string[] Targets { get; } = ["Floor", "Wall"];
    public string[] Materials { get; } = ["Tiles / flooring", "Paint"];
    public string[] EditModes { get; } = ["Preview", "Edit boundary", "Edit perspective", "Protect area"];
    public bool HasRoom => room is not null;
    public bool HasSurface => Surface is not null;
    public bool IsPaint => Material == "Paint";
    public bool CanDetect => HasRoom && HasConsent && !IsBusy;
    public bool CanExport => PreviewPng is not null && !IsRendering && !IsBusy && ErrorMessage.Length == 0;
    public byte[]? DisplayPng => ShowBefore || PreviewPng is null ? RoomPng : PreviewPng;
    public string GeometryHint => EditMode switch
    {
        "Edit boundary" => "Drag green points to trim the surface. To include areas AI missed, turn off the object mask and protect furniture manually.",
        "Edit perspective" => "Drag the four blue corners in perimeter order to align the tile perspective.",
        "Protect area" => "Drag a rectangle over furniture or another area that should keep its original appearance.",
        _ => "Use Before to compare. Review edges and furniture before exporting."
    };

    [ObservableProperty] private GalleryProduct? selectedProduct;
    [ObservableProperty] private string target = "Floor";
    [ObservableProperty] private string material = "Tiles / flooring";
    [ObservableProperty] private string editMode = "Preview";
    [ObservableProperty] private string paintHex = "#D9CDB9";
    [ObservableProperty] private double columns = 6;
    [ObservableProperty] private double rows = 6;
    [ObservableProperty] private double grout = .015;
    [ObservableProperty] private bool rotate;
    [ObservableProperty] private bool hasConsent;
    [ObservableProperty] private bool keepAiMask = true;
    [ObservableProperty] private bool showBefore;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isRendering;
    [ObservableProperty] private string statusMessage = "Import a customer's room photo to start.";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string swatchMessage = "Use a flat, cropped product swatch for the best tile preview.";
    [ObservableProperty] private byte[]? roomPng;
    [ObservableProperty] private byte[]? previewPng;
    [ObservableProperty] private RoomSurface? surface;

    partial void OnSelectedProductChanged(GalleryProduct? value) => _ = LoadProductAsync();
    partial void OnTargetChanged(string value)
    {
        CancelDetection(); detected = null; Surface = null; PreviewPng = null;
        StatusMessage = "Detect the new surface before applying a product.";
    }
    partial void OnMaterialChanged(string value) { OnPropertyChanged(nameof(IsPaint)); QueueRender(); }
    partial void OnPaintHexChanged(string value) => QueueRender();
    partial void OnColumnsChanged(double value) => QueueRender();
    partial void OnRowsChanged(double value) => QueueRender();
    partial void OnGroutChanged(double value) => QueueRender();
    partial void OnRotateChanged(bool value) => QueueRender();
    partial void OnHasConsentChanged(bool value) => OnPropertyChanged(nameof(CanDetect));
    partial void OnKeepAiMaskChanged(bool value) => QueueRender();
    partial void OnIsBusyChanged(bool value) { OnPropertyChanged(nameof(CanDetect)); OnPropertyChanged(nameof(CanExport)); }
    partial void OnIsRenderingChanged(bool value) => OnPropertyChanged(nameof(CanExport));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(CanExport));
    partial void OnShowBeforeChanged(bool value) => OnPropertyChanged(nameof(DisplayPng));
    partial void OnRoomPngChanged(byte[]? value) => OnPropertyChanged(nameof(DisplayPng));
    partial void OnPreviewPngChanged(byte[]? value) { OnPropertyChanged(nameof(DisplayPng)); OnPropertyChanged(nameof(CanExport)); }
    partial void OnEditModeChanged(string value) => OnPropertyChanged(nameof(GeometryHint));
    partial void OnSurfaceChanged(RoomSurface? value) { OnPropertyChanged(nameof(HasSurface)); QueueRender(); }

    public async Task LoadProductAsync()
    {
        var version = ++productVersion;
        texture = null; InvalidateRender(); PreviewPng = null;
        var selected = SelectedProduct;
        if (selected is null) return;
        try
        {
            var bytes = await loadProductImage(selected);
            var image = bytes is null ? null : await Task.Run(() => RoomImageCodec.Decode(bytes, 512).Pixels);
            if (disposed || version != productVersion) return;
            texture = image;
            SwatchMessage = image is null ? "This product has no photo. Import a flat tile swatch, or choose Paint and enter its colour." : "Using the catalog photo. Import a cropped, flat swatch if the photo includes a background.";
            if (image is not null)
            {
                int i = ((image.Height / 2) * image.Width + image.Width / 2) * 4;
                PaintHex = $"#{image.Rgba[i]:X2}{image.Rgba[i + 1]:X2}{image.Rgba[i + 2]:X2}";
            }
            QueueRender();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!disposed && version == productVersion) ErrorMessage = "Could not load this product photo. Import a tile swatch to continue.";
        }
    }

    public async Task ImportRoomAsync(byte[] data)
    {
        CancelDetection(); InvalidateRender();
        var (prepared, png) = await Task.Run(() =>
        {
            var image = RoomImageCodec.Decode(data);
            return (image, RoomImageCodec.Encode(image.Pixels));
        });
        if (disposed) return;
        room = prepared; detected = null; Surface = null; PreviewPng = null; ShowBefore = false; HasConsent = false;
        RoomPng = png;
        ErrorMessage = ""; StatusMessage = "Choose Floor or Wall and enable the free on-device AI. First use downloads a model; room photos stay here.";
        OnPropertyChanged(nameof(HasRoom)); OnPropertyChanged(nameof(CanDetect));
    }

    public async Task ImportSwatchAsync(byte[] data)
    {
        var selected = SelectedProduct;
        var image = await Task.Run(() => RoomImageCodec.Decode(data, 512));
        if (disposed || !ReferenceEquals(selected, SelectedProduct)) return;
        ++productVersion; texture = image.Pixels;
        SwatchMessage = "Using your imported swatch for this product. Switching products restores their catalog photo.";
        QueueRender();
    }

    [RelayCommand]
    public async Task DetectAsync()
    {
        if (!CanDetect || room is null || disposed) return;
        CancelDetection(); var request = new CancellationTokenSource(); detectionCancellation = request;
        IsBusy = true; ErrorMessage = ""; StatusMessage = "Preparing free on-device AI. The first model download is about 238 MB…";
        var photograph = room; var selectedTarget = Target;
        try
        {
            var result = await detector.DetectAsync(photograph.Jpeg, selectedTarget.ToLowerInvariant(), request.Token);
            if (disposed || request.IsCancellationRequested || !ReferenceEquals(request, detectionCancellation)) return;
            KeepAiMask = true; detected = result.Surface?.Copy(); Surface = result.Surface?.Copy(); EditMode = "Preview";
            StatusMessage = result.Surface is null ? "No surface detected. " + result.Message
                : $"AI confidence {result.Confidence:P0}. {result.Message} Review and correct the edges before sharing.";
            if (result.Surface is null) PreviewPng = null;
        }
        catch (OperationCanceledException) { if (!disposed && ReferenceEquals(request, detectionCancellation)) StatusMessage = "Detection cancelled. You can try again."; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!disposed && ReferenceEquals(request, detectionCancellation))
            {
                ErrorMessage = e is InvalidOperationException or InvalidDataException ? e.Message : "Could not run local AI detection. If the model has not downloaded yet, connect to the internet and try again.";
                StatusMessage = "Detection did not complete.";
            }
        }
        finally
        {
            if (ReferenceEquals(request, detectionCancellation)) { detectionCancellation = null; if (!disposed) IsBusy = false; }
            request.Dispose();
        }
    }

    [RelayCommand] public void CancelDetection()
    {
        detectionCancellation?.Cancel(); detectionCancellation = null; IsBusy = false;
        if (!disposed) StatusMessage = "Detection cancelled. You can try again.";
    }
    [RelayCommand] private void ResetEdges() { if (detected is not null) Surface = detected.Copy(); }
    [RelayCommand] private void UndoProtection()
    {
        if (Surface is { Exclusions.Length: > 0 } s) Surface = s with { Exclusions = s.Exclusions[..^1] };
    }
    public void SetEditedSurface(RoomSurface value)
    {
        try { value.Validate(); ErrorMessage = ""; Surface = value; }
        catch (InvalidDataException e) { ErrorMessage = e.Message; OnPropertyChanged(nameof(Surface)); }
    }
    private void InvalidateRender() { ++renderVersion; renderCancellation?.Cancel(); IsRendering = false; }
    private void QueueRender() { if (!disposed) _ = RenderAsync(); }
    public async Task RenderAsync()
    {
        InvalidateRender();
        if (room is null || Surface is null || disposed) { IsRendering = false; PreviewPng = null; return; }
        var version = renderVersion; var request = new CancellationTokenSource();
        renderCancellation = request; var token = request.Token;
        IsRendering = true; ErrorMessage = "";
        try
        {
            var color = PaintHex.Trim().TrimStart('#');
            if (IsPaint && (color.Length != 6 || !uint.TryParse(color, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)))
                throw new InvalidDataException("Enter a six-digit paint colour, for example #D9CDB9.");
            uint rgb = IsPaint ? uint.Parse(color, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
            var options = new RoomRenderOptions(IsPaint, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, Columns, Rows, Grout, Rotate);
            var source = room.Pixels; var swatch = texture; var geometry = Surface.Copy();
            if (!KeepAiMask) geometry = geometry with { PixelMask = null };
            var bytes = await Task.Run(() => RoomImageCodec.Encode(RoomRenderer.Render(source, swatch, geometry, options, token)), token);
            if (!disposed && version == renderVersion) PreviewPng = bytes;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!disposed && version == renderVersion) { PreviewPng = null; ErrorMessage = e is InvalidDataException ? e.Message : "Could not render this surface. Adjust its edges or choose another photo."; }
        }
        finally
        {
            if (ReferenceEquals(renderCancellation, request)) renderCancellation = null;
            request.Dispose();
            if (!disposed && version == renderVersion) IsRendering = false;
        }
    }
    public void Dispose()
    {
        disposed = true; ++productVersion; CancelDetection(); InvalidateRender();
        room = null; texture = null; detected = null; RoomPng = null; PreviewPng = null; Surface = null;
    }
}
