using Avalonia;
using Avalonia.Controls;

namespace HisabPro.Desktop.Controls;

// Evenly sized cards fill each row and collapse naturally to one column on phones.
public sealed class GalleryWrapPanel : Panel
{
    private const double Gap = 18;
    private int Columns(double width) => Math.Max(1, (int)((width + Gap) / 250));

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1000;
        var columns = Columns(width);
        var cardWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        var rowHeight = 0d;
        var height = 0d;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(cardWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, Children[i].DesiredSize.Height);
            if (i % columns == columns - 1 || i == Children.Count - 1)
            {
                height += rowHeight + (i >= columns ? Gap : 0);
                rowHeight = 0;
            }
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var width = Math.Max(0, (finalSize.Width - Gap * (columns - 1)) / columns);
        var y = 0d;
        for (var row = 0; row * columns < Children.Count; row++)
        {
            var items = Children.Skip(row * columns).Take(columns).ToArray();
            var height = items.Max(child => child.DesiredSize.Height);
            for (var col = 0; col < items.Length; col++)
                items[col].Arrange(new Rect(col * (width + Gap), y, width, height));
            y += height + Gap;
        }
        return finalSize;
    }
}
