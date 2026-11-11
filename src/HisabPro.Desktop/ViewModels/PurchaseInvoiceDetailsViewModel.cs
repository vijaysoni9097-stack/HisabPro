using System.Windows.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;

namespace HisabPro.Desktop.ViewModels;

public sealed record PurchaseItemDetails(int Id, int? ProductId, string ItemName, string UnitCode, string? HsnSac,
    decimal Quantity, decimal UnitPrice, decimal DiscountPercent, decimal GstRatePercent, decimal TaxableAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount, decimal LineTotal, decimal ReturnedQuantity, ICommand? OpenItemCommand)
{
    public bool CanShowSuppliers => OpenItemCommand is not null;
    public string QuantityAndRate => $"{Quantity:0.####} {UnitCode} × {MoneyText.Rate(UnitPrice)}";
    public string DiscountAndGst => $"Discount {DiscountPercent:0.###}% · GST {GstRatePercent:0.###}%";
    public string HsnLabel => string.IsNullOrWhiteSpace(HsnSac) ? "HSN / SAC not recorded" : $"HSN / SAC {HsnSac}";
    public bool HasReturns => ReturnedQuantity > 0;
    public string ReturnsLabel => $"Returned {ReturnedQuantity:0.####} {UnitCode} against this purchase";
}

public sealed record PurchaseNoteDetails(string NoteNumber, string Kind, string Reference, string Reason,
    DateTime DateUtc, decimal TotalAmount, decimal BalanceChange)
{
    public string DateLabel => DateUtc.ToLocalTime().ToString("dd MMM yyyy");
    public string BalanceEffect => BalanceChange == 0 ? "Already accounted for by the return"
        : BalanceChange < 0 ? $"Reduces amount due by {MoneyText.Format(-BalanceChange)}" : $"Adds {MoneyText.Format(BalanceChange)} to the amount due";
}

public sealed class PurchaseInvoiceDetailsViewModel
{
    public int Id { get; }
    public string PurchaseNumber { get; }
    public string SupplierName { get; }
    public string SupplierInvoiceNumber { get; }
    public string SupplierGstin { get; }
    public string SellerStateCode { get; }
    public string SupplierStateCode { get; }
    public string DateLabel { get; }
    public string PriceBasis { get; }
    public string PaymentMethod { get; }
    public decimal TaxableAmount { get; }
    public decimal DiscountAmount { get; }
    public decimal CgstAmount { get; }
    public decimal SgstAmount { get; }
    public decimal IgstAmount { get; }
    public decimal AdditionalCharges { get; }
    public decimal GrandTotal { get; }
    public decimal AmountPaid { get; }
    public decimal NoteAdjustment { get; }
    public decimal Balance => GrandTotal - AmountPaid + NoteAdjustment;
    public string BalanceLabel => Balance < 0 ? "Supplier credit available" : "Supplier ko dena hai";
    public bool HasNotes => Notes.Count > 0;
    public bool HasItems => Items.Count > 0;
    public IReadOnlyList<PurchaseItemDetails> Items { get; }
    public IReadOnlyList<PurchaseNoteDetails> Notes { get; }
    public PurchaseInvoiceDetailsViewModel(PurchaseInvoice invoice, IReadOnlyList<SupplierNote> notes, Func<int, ICommand> openItem)
    {
        Id = invoice.Id; PurchaseNumber = invoice.PurchaseNumber; SupplierName = invoice.SupplierName;
        SupplierInvoiceNumber = Recorded(invoice.SupplierInvoiceNumber); SupplierGstin = Recorded(invoice.SupplierGstin);
        SellerStateCode = Recorded(invoice.SellerStateCode); SupplierStateCode = Recorded(invoice.SupplierStateCode);
        DateLabel = invoice.PurchasedAtUtc.ToLocalTime().ToString("dd MMM yyyy");
        PriceBasis = invoice.PricesIncludeGst ? "Purchase rates include GST" : "Purchase rates exclude GST";
        PaymentMethod = invoice.PaymentMode == "Credit" ? "Pay later" : invoice.PaymentMode;
        TaxableAmount = invoice.TaxableAmount; DiscountAmount = invoice.DiscountAmount;
        CgstAmount = invoice.CgstAmount; SgstAmount = invoice.SgstAmount; IgstAmount = invoice.IgstAmount;
        AdditionalCharges = invoice.AdditionalCharges; GrandTotal = invoice.GrandTotal; AmountPaid = invoice.AmountPaid;
        NoteAdjustment = notes.Sum(note => note.PayableChange);
        var returns = notes.Where(note => note.Kind == SupplierNoteKind.PurchaseReturnDebit).SelectMany(note => note.Lines)
            .GroupBy(line => line.PurchaseInvoiceLineId).ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        Items = invoice.Lines.OrderBy(line => line.Id).Select(line => new PurchaseItemDetails(line.Id, line.ProductId,
            line.ItemName, line.UnitCode, line.HsnSac, line.Quantity, line.UnitPrice, line.DiscountPercent, line.GstRatePercent,
            line.TaxableAmount, line.CgstAmount, line.SgstAmount, line.IgstAmount, line.LineTotal,
            returns.GetValueOrDefault(line.Id), line.ProductId is int id ? openItem(id) : null)).ToList().AsReadOnly();
        Notes = notes.Select(note => new PurchaseNoteDetails(note.NoteNumber, note.KindLabel,
            Recorded(note.SupplierDocumentNumber), note.Reason, note.DocumentDateUtc, note.TotalAmount, note.PayableChange)).ToList().AsReadOnly();
    }
    private static string Recorded(string? value) => string.IsNullOrWhiteSpace(value) ? "Not recorded" : value;
}

