using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class ProductStockView : UserControl
{
    public ProductStockView() => InitializeComponent();

    private void StockListSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not ListBox list) return;

        // A two-way binding cannot apply a rejected selection while it is still
        // updating its source. Restore the highlight once that update completes.
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is ProductStockViewModel viewModel &&
                !Equals(list.SelectedItem, viewModel.SelectedStockItem))
            {
                list.SetCurrentValue(SelectingItemsControl.SelectedItemProperty, viewModel.SelectedStockItem);
            }
        });
    }
}
