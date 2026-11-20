using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace HisabPro.Desktop.Controls;

// Keep both forms alive when switching panes, including their current drafts.
public sealed class AdaptiveTwoPane : Grid
{
    public string FirstTitle { get; set; } = "Details";
    public string SecondTitle { get; set; } = "Summary";
    private ColumnDefinitions? wideColumns;
    private Border? first;
    private Border? second;
    private StackPanel? tabs;
    private bool showSecond;

    protected override void OnInitialized()
    {
        base.OnInitialized();
        wideColumns = ColumnDefinitions;
        var panes = Children.ToArray();
        if (panes.Length != 2) throw new InvalidOperationException("A two-pane view requires two children.");
        Children.Clear();
        first = new Border { Child = panes[0] };
        second = new Border { Child = panes[1] };
        tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 10) };
        var firstButton = new Button { Content = FirstTitle };
        var secondButton = new Button { Content = SecondTitle };
        firstButton.Click += (_, _) => { showSecond = false; Reflow(); };
        secondButton.Click += (_, _) => { showSecond = true; Reflow(); };
        tabs.Children.Add(firstButton);
        tabs.Children.Add(secondButton);
        Children.Add(first); Children.Add(second); Children.Add(tabs);
        SizeChanged += (_, _) => Reflow();
        Reflow();
    }

    public void Reveal(Control target)
    {
        if (second is null) return;
        showSecond = ReferenceEquals(target, second.Child) || target.GetVisualAncestors().Contains(second);
        Reflow();
    }

    private void Reflow()
    {
        if (first is null || second is null || tabs is null) return;
        var compact = Bounds.Width < 720;
        ColumnDefinitions = compact ? new ColumnDefinitions("*") : wideColumns!;
        RowDefinitions = new RowDefinitions(compact ? "Auto,*" : "*");
        tabs.IsVisible = compact;
        Grid.SetRow(first, compact ? 1 : 0); Grid.SetRow(second, compact ? 1 : 0);
        Grid.SetColumn(second, compact ? 0 : 1);
        first.IsVisible = !compact || !showSecond;
        second.IsVisible = !compact || showSecond;
    }
}
