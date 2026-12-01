namespace HisabPro.Core.Visualization;

public sealed record SegmentedRoom(RoomSurface? Surface, double Confidence);

public static class LocalSurfaceSegmentation
{
    // ADE20K's zero-based label order: wall=0, floor=3. The pinned model has 150 classes.
    public static SegmentedRoom FromLogits(float[] logits, int width, int height, string target, CancellationToken cancellation = default)
    {
        if (target is not ("floor" or "wall") || width < 2 || height < 2 || width > 512 || height > 512 || logits.Length != (long)150 * width * height)
            throw new InvalidDataException("The local AI model returned invalid dimensions.");
        const int edge = 256;
        var mask = new byte[edge * edge]; var probabilities = new float[mask.Length];
        Span<float> scores = stackalloc float[150];
        int label = target == "floor" ? 3 : 0, planeSize = width * height;
        for (int y = 0; y < edge; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            double sy = Math.Clamp((y + .5) * height / edge - .5, 0, height - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, height - 1); float fy = (float)(sy - y0);
            for (int x = 0; x < edge; x++)
            {
                double sx = Math.Clamp((x + .5) * width / edge - .5, 0, width - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, width - 1); float fx = (float)(sx - x0);
                float best = float.NegativeInfinity; int winner = -1;
                for (int c = 0; c < 150; c++)
                {
                    int p = c * planeSize;
                    float a = logits[p + y0 * width + x0] * (1 - fx) + logits[p + y0 * width + x1] * fx;
                    float b = logits[p + y1 * width + x0] * (1 - fx) + logits[p + y1 * width + x1] * fx;
                    float score = a * (1 - fy) + b * fy;
                    if (!float.IsFinite(score)) throw new InvalidDataException("The local AI returned invalid scores.");
                    scores[c] = score;
                    if (score > best) { best = score; winner = c; }
                }
                if (winner != label) continue;
                double total = 0; foreach (var score in scores) total += Math.Exp(score - best);
                var probability = 1 / total;
                if (probability < .35) continue;
                mask[y * edge + x] = 1; probabilities[y * edge + x] = (float)probability;
            }
        }
        return FromMask(mask, probabilities, edge, edge, target, cancellation);
    }

    internal static SegmentedRoom FromMask(byte[] mask, float[] probabilities, int width, int height, string target, CancellationToken cancellation)
    {
        // Choose the largest connected visible surface; other objects remain outside the pixel mask.
        var visited = new bool[mask.Length]; var queue = new int[mask.Length]; var largest = Array.Empty<int>();
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 0 || visited[i]) continue;
            cancellation.ThrowIfCancellationRequested();
            int count = 1; queue[0] = i; visited[i] = true;
            for (int cursor = 0; cursor < count; cursor++)
            {
                int p = queue[cursor], x = p % width, y = p / width;
                void Add(int q) { if (!visited[q] && mask[q] != 0) { visited[q] = true; queue[count++] = q; } }
                if (x > 0) Add(p - 1); if (x + 1 < width) Add(p + 1);
                if (y > 0) Add(p - width); if (y + 1 < height) Add(p + width);
            }
            if (count > largest.Length) largest = queue[..count];
        }
        if (largest.Length < mask.Length * .005) return new(null, 0);
        var selected = new byte[mask.Length]; double confidence = 0;
        foreach (var p in largest) { selected[p] = 1; confidence += probabilities[p]; }
        // The hull supplies editable handles; the full pixel mask preserves the detailed object edges.
        var border = new List<SurfacePoint>();
        for (int y = 0; y < height; y++)
        {
            int left = width, right = -1;
            for (int x = 0; x < width; x++) if (selected[y * width + x] != 0) { left = Math.Min(left, x); right = x; }
            if (right < left) continue;
            border.Add(new((double)left / width, (double)y / height));
            border.Add(new((double)left / width, (double)(y + 1) / height));
            border.Add(new((double)(right + 1) / width, (double)y / height));
            border.Add(new((double)(right + 1) / width, (double)(y + 1) / height));
        }
        var hull = Hull(border);
        double minY = hull.Min(p => p.Y), maxY = hull.Max(p => p.Y), minX = hull.Min(p => p.X), maxX = hull.Max(p => p.X);
        var upper = border.Where(p => p.Y <= minY + (maxY - minY) * .12).ToArray();
        var lower = border.Where(p => p.Y >= maxY - (maxY - minY) * .12).ToArray();
        SurfacePoint[] plane = target == "floor"
            ? [new(upper.Min(p => p.X), minY), new(upper.Max(p => p.X), minY), new(lower.Max(p => p.X), maxY), new(lower.Min(p => p.X), maxY)]
            : [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)];
        var surface = new RoomSurface(hull, plane, []) { PixelMask = new(width, height, selected) };
        try { surface.Validate(); }
        catch (InvalidDataException)
        {
            surface = surface with { Plane = [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)] };
            try { surface.Validate(); } catch (InvalidDataException) { return new(null, 0); }
        }
        return new(surface, confidence / largest.Length);
    }

    private static SurfacePoint[] Hull(List<SurfacePoint> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        static double Cross(SurfacePoint a, SurfacePoint b, SurfacePoint c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        var result = new List<SurfacePoint>();
        foreach (var point in sorted) { while (result.Count >= 2 && Cross(result[^2], result[^1], point) <= 0) result.RemoveAt(result.Count - 1); result.Add(point); }
        var lower = result.Count;
        foreach (var point in sorted.Reverse().Skip(1)) { while (result.Count > lower && Cross(result[^2], result[^1], point) <= 0) result.RemoveAt(result.Count - 1); result.Add(point); }
        if (result.Count > 1) result.RemoveAt(result.Count - 1);
        while (result.Count > 32)
        {
            int remove = Enumerable.Range(0, result.Count).MinBy(i => Math.Abs(Cross(result[(i + result.Count - 1) % result.Count], result[i], result[(i + 1) % result.Count])));
            result.RemoveAt(remove);
        }
        return result.ToArray();
    }
}
