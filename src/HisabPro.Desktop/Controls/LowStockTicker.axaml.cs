using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class LowStockTicker : UserControl
{
    private const double PixelsPerSecond = 48;
    private readonly DispatcherTimer animationTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch clock = new();
    private readonly TranslateTransform translation = new();
    private readonly Border viewport;
    private readonly Canvas strip;
    private readonly TextBlock first;
    private readonly TextBlock second;
    private LowStockTickerViewModel? viewModel;
    private bool attached;
    private bool sessionActive = true;
    private double segmentWidth;
    private double offset;
    private TimeSpan previousFrame;

    public LowStockTicker()
    {
        InitializeComponent();
        viewport = this.FindControl<Border>("TickerViewport")!;
        strip = this.FindControl<Canvas>("TickerStrip")!;
        first = this.FindControl<TextBlock>("FirstTickerCopy")!;
        second = this.FindControl<TextBlock>("SecondTickerCopy")!;
        strip.RenderTransform = translation;
        viewport.SizeChanged += (_, _) => RebuildStrip();
        DataContextChanged += (_, _) =>
        {
            if (viewModel is not null) viewModel.PropertyChanged -= OnViewModelChanged;
            viewModel = DataContext as LowStockTickerViewModel;
            if (viewModel is not null) viewModel.PropertyChanged += OnViewModelChanged;
            RebuildStrip();
        };
        AttachedToVisualTree += (_, _) => { attached = true; RebuildStrip(); };
        DetachedFromVisualTree += (_, _) => { attached = false; UpdateAnimation(); };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty) UpdateAnimation();
        };
        animationTimer.Tick += (_, _) =>
        {
            if (segmentWidth <= 0) return;
            var now = clock.Elapsed;
            offset = (offset + PixelsPerSecond * (now - previousFrame).TotalSeconds) % segmentWidth;
            previousFrame = now;
            translation.X = -offset;
        };
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LowStockTickerViewModel.TickerText)) RebuildStrip();
        else if (args.PropertyName == nameof(LowStockTickerViewModel.HasLowStockItems)) UpdateAnimation();
    }

    private void RebuildStrip()
    {
        var text = viewModel?.TickerText ?? string.Empty;
        offset = 0;
        translation.X = 0;
        segmentWidth = 0;
        first.Text = second.Text = string.Empty;
        if (text.Length > 0 && viewport.Bounds.Width > 0)
        {
            var segment = text + "    •    ";
            first.Text = segment;
            first.Measure(new Size(double.PositiveInfinity, 34));
            var width = first.DesiredSize.Width;
            if (width > 0)
            {
                // Two identical strips each cover the viewport, including a single short alert.
                // Wrapping the first behind the second produces continuous, gap-free scrolling.
                var repeats = Math.Max(1, (int)Math.Ceiling(viewport.Bounds.Width / width));
                first.Text = second.Text = string.Concat(Enumerable.Repeat(segment, repeats));
                first.Measure(new Size(double.PositiveInfinity, 34));
                segmentWidth = first.DesiredSize.Width;
                Canvas.SetLeft(second, segmentWidth);
                strip.Width = segmentWidth * 2;
            }
        }
        UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        if (attached && sessionActive && IsVisible && viewModel?.HasLowStockItems == true && segmentWidth > 0)
        {
            previousFrame = clock.Elapsed;
            if (!clock.IsRunning) clock.Start();
            animationTimer.Start();
        }
        else
        {
            animationTimer.Stop();
            clock.Stop();
        }
    }

    public void SetSessionActive(bool active)
    {
        sessionActive = active;
        UpdateAnimation();
    }
}
