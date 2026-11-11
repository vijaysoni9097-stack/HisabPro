using System.Windows.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;

namespace HisabPro.Desktop.ViewModels;

public sealed record ProductPurchaseRateRow(int LineId, int InvoiceId, string PurchaseNumber, string? SupplierInvoiceNumber,
    string SupplierName, string? SupplierGstin, DateTime PurchasedAtUtc, string ItemName, string UnitCode, decimal Quantity,
    decimal UnitPrice, decimal DiscountPercent, decimal GstRatePercent, bool PricesIncludeGst, decimal TaxableAmount, decimal LineTotal)
{
    public decimal ReturnedQuantity { get; init; }
    public ICommand OpenInvoiceCommand { get; init; } = null!;
    public string DateLabel => PurchasedAtUtc.ToLocalTime().ToString("dd MMM yyyy");
    public string RateLabel => $"{MoneyText.Rate(UnitPrice)} / {UnitCode}";
    public string QuantityLabel => $"Purchased {Quantity:0.####} {UnitCode}";
    public string RateBasis => $"{(PricesIncludeGst ? "GST included" : "GST extra")} · GST {GstRatePercent:0.###}% · Discount {DiscountPercent:0.###}%";
    public string NetRateLabel => Quantity > 0 ? $"After discount, before GST: {MoneyText.Rate(TaxableAmount / Quantity)} / {UnitCode}" : "Net rate not recorded";
    public string BillReference => string.IsNullOrWhiteSpace(SupplierInvoiceNumber) ? PurchaseNumber : $"{PurchaseNumber} · Supplier bill {SupplierInvoiceNumber}";
    public bool HasReturns => ReturnedQuantity > 0;
    public string ReturnsLabel => ReturnedQuantity >= Quantity ? "Fully returned" : $"Returned {ReturnedQuantity:0.####} {UnitCode}";
}

public sealed record SupplierPurchaseRateSummary(ProductPurchaseRateRow LatestPurchase, int PurchaseLineCount)
{
    public string SupplierName => LatestPurchase.SupplierName;
    public string SupplierGstin => string.IsNullOrWhiteSpace(LatestPurchase.SupplierGstin) ? "GSTIN not recorded" : LatestPurchase.SupplierGstin;
    public string RateLabel => LatestPurchase.RateLabel;
    public string RateBasis => LatestPurchase.RateBasis;
    public string NetRateLabel => LatestPurchase.NetRateLabel;
    public string LastPurchased => $"Last purchased {LatestPurchase.DateLabel}";
    public ICommand OpenInvoiceCommand => LatestPurchase.OpenInvoiceCommand;
}

public sealed class ProductPurchaseHistoryViewModel
{
    public int ProductId { get; }
    public string ProductName { get; }
    public string Sku { get; }
    public bool IsArchived { get; }
    public IReadOnlyList<ProductPurchaseRateRow> Purchases { get; }
    public IReadOnlyList<SupplierPurchaseRateSummary> Suppliers { get; }
    public bool HasPurchases => Purchases.Count > 0;
    public string Summary => $"{Suppliers.Count} supplier rate {(Suppliers.Count == 1 ? "record" : "records")} · {Purchases.Count} purchase {(Purchases.Count == 1 ? "line" : "lines")}";
    public ProductPurchaseHistoryViewModel(Product product, IReadOnlyList<ProductPurchaseRateRow> rows)
    {
        ProductId = product.Id; ProductName = product.Name; Sku = product.Sku; IsArchived = !product.IsActive;
        Purchases = rows.OrderByDescending(row => row.PurchasedAtUtc).ThenByDescending(row => row.InvoiceId).ThenByDescending(row => row.LineId).ToList().AsReadOnly();
        Suppliers = Purchases.GroupBy(row => (Supplier: string.IsNullOrWhiteSpace(row.SupplierGstin)
                ? "NAME:" + row.SupplierName.Trim().ToUpperInvariant() : "GST:" + row.SupplierGstin.Trim().ToUpperInvariant(),
                Unit: row.UnitCode.Trim().ToUpperInvariant(), row.PricesIncludeGst))
            .Select(group => new SupplierPurchaseRateSummary(group.First(), group.Count()))
            .OrderBy(row => row.SupplierName).ThenBy(row => row.RateLabel).ToList().AsReadOnly();
    }
}
