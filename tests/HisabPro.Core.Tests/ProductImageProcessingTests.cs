using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HisabPro.Desktop.Controls;
using HisabPro.Desktop.ViewModels;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ProductImageProcessingTests
{
    static ProductImageProcessingTests() => Avalonia.Skia.SkiaPlatform.Initialize();

    [Theory]
    [InlineData(1600, 800)]
    [InlineData(800, 1600)]
    public void EncodesNoisyImagesAsBoundedPngsWithoutChangingTheirProportions(int width, int height)
    {
        using var sourceBitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using (var pixels = sourceBitmap.Lock())
        {
            var noise = new byte[pixels.RowBytes * height];
            new Random(42).NextBytes(noise);
            System.Runtime.InteropServices.Marshal.Copy(noise, 0, pixels.Address, noise.Length);
        }
        using var source = new MemoryStream();
        sourceBitmap.Save(source);
        source.Position = 0;
        var data = ProductImageEditor.NormalizeImage(source);
        Assert.InRange(data.Length, 1, ProductImageViewModel.MaxStoredBytes);
        Assert.Equal(new byte[] { 137, 80, 78, 71 }, data.Take(4));
        using var decoded = new Bitmap(new MemoryStream(data));
        Assert.InRange(decoded.PixelSize.Width, 1, 1024);
        Assert.InRange(decoded.PixelSize.Height, 1, 1024);
        Assert.InRange(Math.Abs((double)width / height - (double)decoded.PixelSize.Width / decoded.PixelSize.Height), 0, 0.01);
    }

    [Fact]
    public void RejectsAnUnreadableImage()
    {
        using var invalid = new MemoryStream([1, 2, 3]);
        Assert.ThrowsAny<Exception>(() => ProductImageEditor.NormalizeImage(invalid));
    }
}
