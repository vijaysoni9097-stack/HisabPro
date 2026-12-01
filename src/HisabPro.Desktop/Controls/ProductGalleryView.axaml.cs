using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop.Controls;

public sealed partial class ProductGalleryView : UserControl
{
    private ProductGalleryViewModel? model;
    private bool visualizerOpen;
    public ProductGalleryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => BindModel();
        AttachedToVisualTree += (_, _) => BindModel();
        DetachedFromVisualTree += (_, _) =>
        {
            if (model is not null) model.PropertyChanged -= ModelChanged;
            model = null;
        };
        SizeChanged += (_, _) =>
        {
            var compact = Bounds.Width < 650;
            GalleryDetailGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "1.4*,*");
            Grid.SetColumn(GalleryDetailGrid.Children[1], compact ? 0 : 1);
            Grid.SetRow(GalleryDetailGrid.Children[1], compact ? 1 : 0);
            GalleryDetailGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
            DetailImage.Height = compact ? 260 : Math.Clamp(Bounds.Height - 220, 300, 560);
        };
        // Arrow navigation applies only while viewing an item, never while typing a search.
        KeyDown += (_, args) =>
        {
            if (model?.HasSelection != true) return;
            if (args.Key == Key.Left) { model.PreviousProductCommand.Execute(null); args.Handled = true; }
            if (args.Key == Key.Right) { model.NextProductCommand.Execute(null); args.Handled = true; }
        };
    }
    private async void OpenRoomVisualizer(object? sender, RoutedEventArgs args)
    {
        if (visualizerOpen || model?.SelectedProduct is not { } selected || TopLevel.GetTopLevel(this) is not Window owner) return;
        visualizerOpen = true;
        try
        {
            var visualizer = new RoomVisualizerViewModel(model.VisualizerProducts, selected, model.GetVisualizerProductImageAsync);
            await new RoomVisualizerWindow(visualizer).ShowDialog(owner);
        }
        finally { visualizerOpen = false; }
    }
    private void BindModel()
    {
        if (model is not null) model.PropertyChanged -= ModelChanged;
        model = DataContext as ProductGalleryViewModel;
        if (model is not null) model.PropertyChanged += ModelChanged;
    }
    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProductGalleryViewModel.VisibleProducts)) GalleryScroll.Offset = default;
        if (args.PropertyName is nameof(ProductGalleryViewModel.SelectedProduct) or nameof(ProductGalleryViewModel.IsShowcase))
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsEffectivelyVisible) return;
                if (model?.HasSelection == true) CloseGalleryProduct.Focus();
                else GallerySearch.Focus();
            });
    }
}
