namespace HisabPro.Core.Visualization;

public readonly record struct SurfacePoint(double X, double Y);

// All coordinates refer to the upright room image and are normalized to 0..1.
public sealed record RoomSurface(SurfacePoint[] Outline, SurfacePoint[] Plane, SurfacePoint[][] Exclusions)
{
    public SurfaceMask? PixelMask { get; init; }
    public RoomSurface Copy() => new([.. Outline], [.. Plane], Exclusions.Select(p => p.ToArray()).ToArray())
        { PixelMask = PixelMask is null ? null : new(PixelMask.Width, PixelMask.Height, [.. PixelMask.Pixels]) };

    public void Validate()
    {
        PixelMask?.Validate();
        ValidatePolygon(Outline, 32);
        ValidatePolygon(Plane, 4);
        if (Plane.Length != 4 || Exclusions.Length > 20) throw new InvalidDataException("Invalid surface geometry.");
        foreach (var polygon in Exclusions) ValidatePolygon(polygon, 32);
        // Perspective corners must form a convex, non-degenerate quadrilateral in perimeter order.
        var signs = Enumerable.Range(0, 4).Select(i => Cross(Plane[i], Plane[(i + 1) % 4], Plane[(i + 2) % 4])).ToArray();
        if (signs.Any(v => Math.Abs(v) < 0.00001) || signs.Any(v => Math.Sign(v) != Math.Sign(signs[0])))
            throw new InvalidDataException("Keep the four perspective corners in perimeter order.");
    }

    private static double Cross(SurfacePoint a, SurfacePoint b, SurfacePoint c) =>
        (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);

    private static void ValidatePolygon(SurfacePoint[] points, int maximum)
    {
        if (points is null || points.Length < 3 || points.Length > maximum || points.Any(p =>
            !double.IsFinite(p.X) || !double.IsFinite(p.Y) || p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1))
            throw new InvalidDataException("Invalid surface boundary.");
        double area = 0;
        for (int i = 0; i < points.Length; i++)
        {
            var a = points[i]; var b = points[(i + 1) % points.Length];
            if (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 0.00001) throw new InvalidDataException("Surface points overlap.");
            area += a.X * b.Y - b.X * a.Y;
            for (int j = i + 2; j < points.Length; j++)
            {
                if (i == 0 && j == points.Length - 1) continue;
                var c = points[j]; var d = points[(j + 1) % points.Length];
                if (Cross(a, b, c) * Cross(a, b, d) < 0 && Cross(c, d, a) * Cross(c, d, b) < 0)
                    throw new InvalidDataException("Surface edges cross. Move the points back into perimeter order.");
            }
        }
        if (Math.Abs(area) < 0.0001) throw new InvalidDataException("The surface is too small.");
    }

    public static bool Contains(SurfacePoint[] polygon, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var a = polygon[i]; var b = polygon[j];
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}

public sealed record SurfaceMask(int Width, int Height, byte[] Pixels)
{
    public void Validate()
    {
        if (Width < 1 || Height < 1 || (long)Width * Height > 262144 || Pixels.Length != Width * Height)
            throw new InvalidDataException("Invalid AI surface mask.");
    }
    public bool Contains(double x, double y) => Pixels[Math.Clamp((int)(y * Height), 0, Height - 1) * Width + Math.Clamp((int)(x * Width), 0, Width - 1)] != 0;
}

public sealed record RoomPixels(int Width, int Height, byte[] Rgba)
{
    public void Validate()
    {
        if (Width < 1 || Height < 1 || (long)Width * Height > 4_000_000 || Rgba.Length != (long)Width * Height * 4)
            throw new InvalidDataException("Invalid preview image dimensions.");
    }
}

public sealed record RoomRenderOptions(bool Paint, byte Red, byte Green, byte Blue,
    double Columns = 6, double Rows = 6, double Grout = 0.015, bool Rotate = false);
