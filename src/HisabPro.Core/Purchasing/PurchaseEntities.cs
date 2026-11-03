namespace HisabPro.Core.Purchasing;

public sealed class PurchaseInvoice
{
    public int Id { get; set; }
    public required string PurchaseNumber { get; set; }
    public required string SupplierName { get; set; }
    public string? SupplierInvoiceNumber { get; set; }
    public string? SupplierGstin { get; set; }
    public required string SellerStateCode { get; set; }
    public required string SupplierStateCode { get; set; }
    public bool PricesIncludeGst { get; set; }
    public DateTime PurchasedAtUtc { get; set; } = DateTime.UtcNow;
    public decimal TaxableAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal AdditionalCharges { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal AmountPaid { get; set; }
    public required string PaymentMode { get; set; }
    public ICollection<PurchaseInvoiceLine> Lines { get; } = new List<PurchaseInvoiceLine>();
}

public sealed class PurchaseInvoiceLine
{
    public int Id { get; set; }
    public int PurchaseInvoiceId { get; set; }
    public int? ProductId { get; set; }
    public required string ItemName { get; set; }
    public required string UnitCode { get; set; }
    public string? HsnSac { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal GstRatePercent { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal LineTotal { get; set; }
}
