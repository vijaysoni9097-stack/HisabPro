using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class PurchaseHistoryBrowserView : UserControl
{
    private readonly Dictionary<object, Vector> offsets = new();
    private PurchaseHistoryBrowserViewModel? model;
    private object? previousPage;
    public PurchaseHistoryBrowserView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (model is not null) model.PropertyChanged -= OnBrowserChanged;
            model = DataContext as PurchaseHistoryBrowserViewModel;
            if (model is not null) model.PropertyChanged += OnBrowserChanged;
            offsets.Clear(); previousPage = null;
        };
    }
    private void OnBrowserChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(model.CurrentPage))
        {
            var scroll = this.FindControl<ScrollViewer>("PurchaseDetailsScroll")!;
            if (previousPage is not null) offsets[previousPage] = scroll.Offset;
            previousPage = model?.CurrentPage;
            var position = previousPage is not null ? offsets.GetValueOrDefault(previousPage) : default;
            Dispatcher.UIThread.Post(() => { scroll.Offset = position; FocusBack(); }, DispatcherPriority.Loaded);
        }
        if (args.PropertyName == nameof(model.IsOpen))
        {
            if (model?.IsOpen == false) { offsets.Clear(); previousPage = null; }
            else Dispatcher.UIThread.Post(FocusBack, DispatcherPriority.Loaded);
        }
    }
    private void FocusBack()
    {
        if (IsEffectivelyVisible) this.FindControl<Button>("PurchaseDetailsBackButton")?.Focus();
    }
}
