using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using HisabPro.Desktop.Controls;
using HisabPro.Desktop.ViewModels;

namespace HisabPro.Desktop;

public sealed partial class MainView
{
    private void ConfigureLowStockTicker(MainWindowViewModel model)
    {
        var ticker = this.FindControl<LowStockTicker>("FooterLowStockTicker")!;
        ticker.SetSessionActive(model.IsAuthenticated);
        var refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        var opened = false;
        void Refresh()
        {
            if (opened && model.IsAuthenticated) _ = model.LowStock.RefreshAsync();
        }
        void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(model.IsAuthenticated)) return;
            ticker.SetSessionActive(model.IsAuthenticated);
            Refresh();
        }
        void OnStockOperationChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != "IsBusy") return;
            if (sender is SalesViewModel { IsBusy: false } or PurchasesViewModel { IsBusy: false } or
                ProductStockViewModel { IsBusy: false } or SupplierNotesViewModel { IsBusy: false } or
                BackupImportViewModel { IsBusy: false }) Refresh();
        }
        INotifyPropertyChanged[] stockSources = [model.Sales, model.Purchases, model.ProductStock,
            model.Purchases.SupplierNotes, model.BackupImport];
        model.PropertyChanged += OnSessionChanged;
        foreach (var source in stockSources) source.PropertyChanged += OnStockOperationChanged;
        refreshTimer.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) => { opened = true; refreshTimer.Start(); Refresh(); };
        DetachedFromVisualTree += (_, _) =>
        {
            opened = false;
            refreshTimer.Stop();
            model.PropertyChanged -= OnSessionChanged;
            foreach (var source in stockSources) source.PropertyChanged -= OnStockOperationChanged;
        };
    }
}
