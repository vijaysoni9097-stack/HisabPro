using CommunityToolkit.Mvvm.Input;

namespace HisabPro.Desktop.ViewModels;

public partial class PurchasesViewModel
{
    private void WirePurchaseHistory(PurchaseLineViewModel line) =>
        line.OpenPurchaseHistoryCommand = new AsyncRelayCommand(async () =>
        {
            if (line.ProductId is int id) await HistoryBrowser.OpenItemAsync(id);
        });
}
