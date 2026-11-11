using CommunityToolkit.Mvvm.Input;

namespace HisabPro.Desktop.ViewModels;

public partial class ProductStockViewModel
{
    public PurchaseHistoryBrowserViewModel HistoryBrowser { get; }
    [RelayCommand]
    private async Task ShowPurchaseHistoryAsync()
    {
        if (editingProductId is int id) await HistoryBrowser.OpenItemAsync(id);
    }
}
