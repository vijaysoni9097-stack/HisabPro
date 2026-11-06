using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HisabPro.Desktop.ViewModels;
using System.Collections.Specialized;

namespace HisabPro.Desktop.Controls;

public sealed partial class PurchasesView : UserControl
{
    private PurchasesViewModel? viewModel;
    public PurchasesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (viewModel is not null) viewModel.Lines.CollectionChanged -= OnLinesChanged;
            viewModel = DataContext as PurchasesViewModel;
            if (viewModel is not null) viewModel.Lines.CollectionChanged += OnLinesChanged;
        };
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.NewItems?.OfType<PurchaseLineViewModel>().LastOrDefault() is not { } line) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsEffectivelyVisible || viewModel?.Lines.Contains(line) != true) return;
            var name = line.IsCatalogItem ? "PurchaseItemQuantityInput" : "PurchaseItemNameInput";
            var control = this.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(control => control.Name == name && control.DataContext == line);
            var card = this.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(border => border.Name == "PurchaseItemCard" && border.DataContext == line);
            (card ?? control)?.BringIntoView();
            if (control is NumericUpDown numeric)
                numeric.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();
            else control?.Focus();
        }, DispatcherPriority.Loaded);
    }
}
