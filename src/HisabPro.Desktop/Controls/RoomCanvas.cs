using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HisabPro.Core.Visualization;

namespace HisabPro.Desktop.Controls;

public sealed class RoomCanvas : Control, IDisposable
{
    private Bitmap? bitmap;
    private byte[]? bytes;
    private RoomSurface? surface, working;
    private string mode = "Preview";
    private bool editable;
    private int vertex = -1;
    private SurfacePoint? protectStart, protectEnd;
    public event Action<RoomSurface>? SurfaceEdited;
    public RoomCanvas() { ClipToBounds = true; MinHeight = 220; }

    public void SetState(byte[]? image, RoomSurface? geometry, string editMode, bool enabled)
    {
        if (!ReferenceEquals(bytes, image))
        {
            bitmap?.Dispose(); bitmap = null; bytes = image;
            if (image is not null) bitmap = new Bitmap(new MemoryStream(image));
        }
        surface = geometry; mode = editMode; editable = enabled;
        InvalidateVisual();
    }

    private Rect ImageRect()
    {
        if (bitmap is null) return default;
        var scale = Math.Min(Bounds.Width / bitmap.PixelSize.Width, Bounds.Height / bitmap.PixelSize.Height);
        var size = new Size(bitmap.PixelSize.Width * scale, bitmap.PixelSize.Height * scale);
        return new Rect((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2, size.Width, size.Height);
    }
    private Point Display(SurfacePoint p) { var r = ImageRect(); return new(r.X + p.X * r.Width, r.Y + p.Y * r.Height); }
    private SurfacePoint Normalize(Point p) { var r = ImageRect(); return new(Math.Clamp((p.X - r.X) / r.Width, 0, 1), Math.Clamp((p.Y - r.Y) / r.Height, 0, 1)); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#E6ECE9")), new Rect(Bounds.Size));
        if (bitmap is null) return;
        context.DrawImage(bitmap, ImageRect());
        var geometry = working ?? surface;
        if (!editable || geometry is null || mode == "Preview") return;
        void DrawPolygon(SurfacePoint[] points, string color, bool handles)
        {
            var path = new StreamGeometry();
            using (var drawing = path.Open())
            {
                drawing.BeginFigure(Display(points[0]), false);
                foreach (var p in points.Skip(1)) drawing.LineTo(Display(p));
                drawing.EndFigure(true);
            }
            var brush = new SolidColorBrush(Color.Parse(color));
            context.DrawGeometry(null, new Pen(brush, 2), path);
            if (handles) foreach (var p in points) context.DrawEllipse(Brushes.White, new Pen(brush, 2), Display(p), 6, 6);
        }
        DrawPolygon(geometry.Outline, "#0D9488", mode == "Edit boundary");
        if (mode == "Edit perspective") DrawPolygon(geometry.Plane, "#2563EB", true);
        foreach (var polygon in geometry.Exclusions) DrawPolygon(polygon, "#E11D48", false);
        if (protectStart is { } a && protectEnd is { } b)
            context.DrawRectangle(null, new Pen(Brushes.Crimson, 2), new Rect(Display(a), Display(b)).Normalize());
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!editable || bitmap is null || surface is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        if (!ImageRect().Contains(position)) return;
        if (mode == "Protect area") protectStart = protectEnd = Normalize(position);
        else if (mode is "Edit boundary" or "Edit perspective")
        {
            var points = mode == "Edit boundary" ? surface.Outline : surface.Plane;
            vertex = Array.FindIndex(points, p => { var d = Display(p) - position; return d.X * d.X + d.Y * d.Y < 196; });
            if (vertex < 0) return;
            working = surface.Copy();
        }
        else return;
        e.Pointer.Capture(this); e.Handled = true; InvalidateVisual();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured != this) return;
        var point = Normalize(e.GetPosition(this));
        if (protectStart is not null) protectEnd = point;
        else if (working is not null && vertex >= 0)
        {
            var polygon = mode == "Edit boundary" ? working.Outline : working.Plane;
            polygon[vertex] = point;
        }
        InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this) return;
        var result = working;
        if (surface is not null && protectStart is { } a && protectEnd is { } b && Math.Abs(a.X - b.X) > .005 && Math.Abs(a.Y - b.Y) > .005 && surface.Exclusions.Length < 20)
        {
            double left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X), top = Math.Min(a.Y, b.Y), bottom = Math.Max(a.Y, b.Y);
            SurfacePoint[] rectangle = [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];
            result = surface with { Exclusions = [.. surface.Exclusions, rectangle] };
        }
        working = null; vertex = -1; protectStart = protectEnd = null;
        e.Pointer.Capture(null);
        if (result is not null) SurfaceEdited?.Invoke(result);
        InvalidateVisual(); e.Handled = true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e); working = null; vertex = -1; protectStart = protectEnd = null; InvalidateVisual();
    }
    public void Dispose() { bitmap?.Dispose(); bitmap = null; bytes = null; surface = working = null; }
}
