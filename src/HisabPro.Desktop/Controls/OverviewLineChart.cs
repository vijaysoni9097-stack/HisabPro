using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed class OverviewLineChart : Control
{
    public static readonly StyledProperty<OverviewLineChartData?> DataProperty =
        AvaloniaProperty.Register<OverviewLineChart, OverviewLineChartData?>(nameof(Data));

    public OverviewLineChartData? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public OverviewLineChart() => MinHeight = 240;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataProperty) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var data = Data;
        if (data is null || data.Labels.Count == 0 || data.Series.Count == 0) return;

        const double left = 64;
        const double right = 18;
        const double top = 18;
        const double bottom = 48;
        var plotWidth = Bounds.Width - left - right;
        var plotHeight = Bounds.Height - top - bottom;
        if (plotWidth <= 40 || plotHeight <= 40) return;

        var allValues = data.Series.SelectMany(series => series.Values).Select(value => (double)value).ToList();
        if (allValues.Count == 0) return;
        var min = allValues.Min();
        var max = allValues.Max();
        var range = max - min;
        if (range == 0) range = Math.Max(Math.Abs(max) * .2, 1);
        var padding = range * .08;
        var axisMin = min >= 0 ? Math.Max(0, min - padding) : min - padding;
        var axisMax = max + padding;
        if (axisMax <= axisMin) axisMax = axisMin + 1;
        var axisRange = axisMax - axisMin;
        var gridBrush = new SolidColorBrush(Color.Parse("#E7EDF2"));
        var labelBrush = new SolidColorBrush(Color.Parse("#8492A6"));
        var font = new Typeface("Inter");

        for (var tick = 0; tick <= 4; tick++)
        {
            var ratio = tick / 4d;
            var y = top + plotHeight * ratio;
            context.DrawLine(new Pen(gridBrush, 1), new Point(left, y), new Point(left + plotWidth, y));
            var value = axisMax - axisRange * ratio;
            var label = FormatAxisValue(value);
            var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                font, 11, labelBrush);
            context.DrawText(text, new Point(left - text.Width - 10, y - text.Height / 2));
        }

        var pointCount = data.Labels.Count;
        var xStep = pointCount <= 1 ? 0 : plotWidth / (pointCount - 1);
        var maxXLabels = Math.Clamp((int)(plotWidth / 82), 3, 12);
        var labelStep = pointCount <= maxXLabels ? 1 : (int)Math.Ceiling((pointCount - 1d) / (maxXLabels - 1));
        for (var index = 0; index < pointCount; index += labelStep)
            DrawXAxisLabel(context, data.Labels[index], left + xStep * index, top + plotHeight + 10, labelBrush, font);
        if (pointCount > 1 && (pointCount - 1) % labelStep != 0)
            DrawXAxisLabel(context, data.Labels[^1], left + plotWidth, top + plotHeight + 10, labelBrush, font);

        foreach (var series in data.Series)
        {
            if (series.Values.Count != pointCount) continue;
            var color = new SolidColorBrush(Color.Parse(series.ColorHex));
            var points = series.Values.Select((value, index) => new Point(
                pointCount == 1 ? left + plotWidth / 2 : left + xStep * index,
                top + plotHeight * (axisMax - (double)value) / axisRange)).ToList();
            if (points.Count > 1)
            {
                var geometry = new StreamGeometry();
                using (var drawing = geometry.Open())
                {
                    drawing.BeginFigure(points[0], false);
                    foreach (var point in points.Skip(1)) drawing.LineTo(point);
                    drawing.EndFigure(false);
                }
                context.DrawGeometry(null, new Pen(color, 2.25), geometry);
            }
            foreach (var point in points)
                context.DrawEllipse(Brushes.White, new Pen(color, 1.8), point, 3.2, 3.2);
        }
    }

    private static void DrawXAxisLabel(DrawingContext context, string label, double x, double y,
        IBrush brush, Typeface font)
    {
        var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            font, 10, brush);
        context.DrawText(text, new Point(x - text.Width / 2, y));
    }

    private static string FormatAxisValue(double value) => Math.Abs(value) switch
    {
        >= 1_000_000 => $"{value / 1_000_000:0.#}m",
        >= 1_000 => $"{value / 1_000:0.#}k",
        _ => value.ToString("0.#", CultureInfo.CurrentCulture)
    };
}
