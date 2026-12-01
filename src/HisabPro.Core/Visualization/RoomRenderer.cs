namespace HisabPro.Core.Visualization;

public static class RoomRenderer
{
    public static RoomPixels Render(RoomPixels room, RoomPixels? texture, RoomSurface surface,
        RoomRenderOptions options, CancellationToken cancellation = default)
    {
        room.Validate(); surface.Validate(); texture?.Validate();
        if (!options.Paint && texture is null) throw new InvalidDataException("Import a flat tile or flooring swatch first.");
        if (!double.IsFinite(options.Columns) || !double.IsFinite(options.Rows) || !double.IsFinite(options.Grout) ||
            options.Columns < 1 || options.Columns > 30 || options.Rows < 1 || options.Rows > 30 || options.Grout < 0 || options.Grout > 0.1)
            throw new InvalidDataException("Choose valid tile counts and grout width.");
        var map = Perspective(surface.Plane);
        var output = room.Rgba.ToArray();
        double mean = 0; int samples = 0;
        bool Inside(double x, double y)
        {
            if (surface.PixelMask is { } mask && !mask.Contains(x, y)) return false;
            if (!RoomSurface.Contains(surface.Outline, x, y)) return false;
            foreach (var polygon in surface.Exclusions) if (RoomSurface.Contains(polygon, x, y)) return false;
            return true;
        }
        for (int y = 0; y < room.Height; y += 8)
        for (int x = 0; x < room.Width; x += 8)
            if (Inside((x + .5) / room.Width, (y + .5) / room.Height)) { mean += Luminance(room.Rgba, (y * room.Width + x) * 4); samples++; }
        mean = samples > 0 ? Math.Max(20, mean / samples) : 128;
        for (int y = 0; y < room.Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = 0; x < room.Width; x++)
            {
                double nx = (x + .5) / room.Width, ny = (y + .5) / room.Height;
                if (!Inside(nx, ny)) continue;
                int i = (y * room.Width + x) * 4;
                double r = options.Red, g = options.Green, b = options.Blue;
                if (!options.Paint)
                {
                    var denominator = map[6] * nx + map[7] * ny + 1;
                    if (Math.Abs(denominator) < 1e-9) continue;
                    var u = (map[0] * nx + map[1] * ny + map[2]) / denominator * options.Columns;
                    var v = (map[3] * nx + map[4] * ny + map[5]) / denominator * options.Rows;
                    u -= Math.Floor(u); v -= Math.Floor(v);
                    if (u < options.Grout || v < options.Grout) r = g = b = 190;
                    else
                    {
                        if (options.Rotate) (u, v) = (v, 1 - u);
                        var tx = Math.Clamp((int)(u * texture!.Width), 0, texture.Width - 1);
                        var ty = Math.Clamp((int)(v * texture.Height), 0, texture.Height - 1);
                        var t = (ty * texture.Width + tx) * 4;
                        r = texture.Rgba[t]; g = texture.Rgba[t + 1]; b = texture.Rgba[t + 2];
                    }
                }
                var shade = Math.Clamp(Luminance(room.Rgba, i) / mean, .35, 1.4);
                output[i] = Channel(r, shade); output[i + 1] = Channel(g, shade); output[i + 2] = Channel(b, shade);
            }
        }
        return new(room.Width, room.Height, output);
    }

    private static byte Channel(double value, double shade) => (byte)Math.Clamp((int)Math.Round(value * shade), 0, 255);
    private static double Luminance(byte[] pixels, int index) => .2126 * pixels[index] + .7152 * pixels[index + 1] + .0722 * pixels[index + 2];

    // Solve image -> unit-square homography. Texture repeats are measured on this plane.
    private static double[] Perspective(SurfacePoint[] plane)
    {
        var matrix = new double[8, 9];
        SurfacePoint[] square = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        for (int i = 0; i < 4; i++)
        {
            var (x, y) = plane[i]; var (u, v) = square[i]; int j = i * 2;
            matrix[j, 0] = x; matrix[j, 1] = y; matrix[j, 2] = 1; matrix[j, 6] = -u * x; matrix[j, 7] = -u * y; matrix[j, 8] = u;
            matrix[j + 1, 3] = x; matrix[j + 1, 4] = y; matrix[j + 1, 5] = 1; matrix[j + 1, 6] = -v * x; matrix[j + 1, 7] = -v * y; matrix[j + 1, 8] = v;
        }
        for (int col = 0; col < 8; col++)
        {
            int pivot = col;
            for (int row = col + 1; row < 8; row++) if (Math.Abs(matrix[row, col]) > Math.Abs(matrix[pivot, col])) pivot = row;
            if (Math.Abs(matrix[pivot, col]) < 1e-10) throw new InvalidDataException("Adjust the perspective corners; the plane is too narrow.");
            for (int k = col; k < 9; k++) (matrix[col, k], matrix[pivot, k]) = (matrix[pivot, k], matrix[col, k]);
            var divisor = matrix[col, col];
            for (int k = col; k < 9; k++) matrix[col, k] /= divisor;
            for (int row = 0; row < 8; row++)
            {
                if (row == col) continue;
                var factor = matrix[row, col];
                for (int k = col; k < 9; k++) matrix[row, k] -= factor * matrix[col, k];
            }
        }
        return Enumerable.Range(0, 8).Select(i => matrix[i, 8]).ToArray();
    }
}
