using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace HisabPro.Desktop.Controls;

// Used only for field/card groups, never for invoice table columns.
public sealed class ResponsiveFormGrid : Grid
{
    private ColumnDefinitions? originalColumns;
    private RowDefinitions? originalRows;
    private (Control Control, int Column, int Row, int Span)[] positions = [];
    private bool? compact;
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        if (originalColumns is not null) return;
        originalColumns = ColumnDefinitions;
        originalRows = RowDefinitions;
        positions = Children.Select(c => (c, GetColumn(c), GetRow(c), GetColumnSpan(c))).ToArray();
        SizeChanged += (_, _) => Reflow();
        Reflow();
    }
    private void Reflow()
    {
        var narrow = Bounds.Width < 480;
        if (compact == narrow) return;
        compact = narrow;
        ColumnDefinitions = narrow ? new ColumnDefinitions("*") : originalColumns!;
        RowDefinitions = narrow ? new RowDefinitions(string.Join(',', positions.Select(_ => "Auto"))) : originalRows!;
        var index = 0;
        foreach (var p in positions.OrderBy(p => p.Row).ThenBy(p => p.Column))
        {
            SetColumn(p.Control, narrow ? 0 : p.Column);
            SetRow(p.Control, narrow ? index++ : p.Row);
            SetColumnSpan(p.Control, narrow ? 1 : p.Span);
        }
    }
}
