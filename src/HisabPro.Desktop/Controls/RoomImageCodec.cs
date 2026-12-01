using System.Runtime.InteropServices;
using HisabPro.Core.Visualization;
using SkiaSharp;

namespace HisabPro.Desktop.Controls;

public sealed record PreparedRoomImage(RoomPixels Pixels, byte[] Jpeg);

public static class RoomImageCodec
{
    public static PreparedRoomImage Decode(byte[] input, int maxEdge = 1280)
    {
        if (input.Length > 10 * 1024 * 1024 || maxEdge is < 64 or > 1280) throw new InvalidDataException("Choose a JPG or PNG smaller than 10 MB.");
        using var codec = SKCodec.Create(new SKMemoryStream(input));
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png))
            throw new InvalidDataException("Choose a valid JPG or PNG photo.");
        if ((long)codec.Info.Width * codec.Info.Height > 40_000_000 || codec.Info.Width < 16 || codec.Info.Height < 16)
            throw new InvalidDataException("Choose a photo between 16 pixels and 40 megapixels.");
        var origin = codec.EncodedOrigin;
        var scale = Math.Min(1f, (float)maxEdge / Math.Max(codec.Info.Width, codec.Info.Height));
        var scaled = codec.GetScaledDimensions(scale);
        using var raw = new SKBitmap(new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (codec.GetPixels(raw.Info, raw.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException("The photo could not be decoded completely.");
        var swap = (int)origin >= 5;
        int width = swap ? raw.Height : raw.Width, height = swap ? raw.Width : raw.Height;
        var outScale = Math.Min(1d, (double)maxEdge / Math.Max(width, height));
        width = Math.Max(1, (int)(width * outScale)); height = Math.Max(1, (int)(height * outScale));
        var source = new byte[raw.ByteCount]; Marshal.Copy(raw.GetPixels(), source, 0, source.Length);
        var output = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            double u = (x + .5) / width, v = (y + .5) / height;
            (double sx, double sy) = (int)origin switch
            {
                2 => (1 - u, v), 3 => (1 - u, 1 - v), 4 => (u, 1 - v),
                5 => (v, u), 6 => (v, 1 - u), 7 => (1 - v, 1 - u), 8 => (1 - v, u), _ => (u, v)
            };
            int from = Math.Clamp((int)(sy * raw.Height), 0, raw.Height - 1) * raw.RowBytes + Math.Clamp((int)(sx * raw.Width), 0, raw.Width - 1) * 4;
            int to = (y * width + x) * 4; var alpha = source[from + 3] / 255d;
            for (int c = 0; c < 3; c++) output[to + c] = (byte)(source[from + c] * alpha + 255 * (1 - alpha));
            output[to + 3] = 255;
        }
        var pixels = new RoomPixels(width, height, output);
        // Re-encoding strips EXIF/GPS and ensures AI and preview use identical upright coordinates.
        return new(pixels, Encode(pixels, false));
    }

    public static byte[] Encode(RoomPixels pixels, bool png = true)
    {
        pixels.Validate();
        using var bitmap = new SKBitmap(new SKImageInfo(pixels.Width, pixels.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        Marshal.Copy(pixels.Rgba, 0, bitmap.GetPixels(), pixels.Rgba.Length);
        using var encoded = bitmap.Encode(png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, png ? 100 : 85);
        if (encoded is null) throw new InvalidDataException("Could not prepare the preview image.");
        var bytes = encoded.ToArray();
        if (!png && bytes.Length > 1_200_000) throw new InvalidDataException("This photo is too detailed to upload. Choose a smaller photo.");
        return bytes;
    }
}
