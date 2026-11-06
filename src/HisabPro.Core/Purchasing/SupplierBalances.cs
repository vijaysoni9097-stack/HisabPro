namespace HisabPro.Core.Purchasing;

public sealed record SupplierAccountBalance(string SupplierName, decimal Balance);

public static class SupplierBalances
{
    public static IReadOnlyList<SupplierAccountBalance> Calculate(IEnumerable<PurchaseInvoice> purchases,
        IEnumerable<SupplierNote> notes)
    {
        var changes = notes.GroupBy(note => note.PurchaseInvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(note => note.PayableChange));
        return purchases.GroupBy(purchase => string.IsNullOrWhiteSpace(purchase.SupplierGstin)
                ? "NAME:" + purchase.SupplierName.Trim().ToUpperInvariant()
                : "GST:" + purchase.SupplierGstin.Trim().ToUpperInvariant())
            .Select(group => new SupplierAccountBalance(group.First().SupplierName,
                group.Sum(purchase => purchase.GrandTotal - purchase.AmountPaid + changes.GetValueOrDefault(purchase.Id))))
            .ToList();
    }
}
