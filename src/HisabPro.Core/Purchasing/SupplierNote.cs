namespace HisabPro.Core.Purchasing;

public enum SupplierNoteKind
{
    PurchaseReturnDebit = 1,
    SupplierCredit = 2,
    SupplierDebit = 3
}

public sealed class SupplierNote
{
    public int Id { get; set; }
    public Guid OperationId { get; set; }
    public required string NoteNumber { get; set; }
    public SupplierNoteKind Kind { get; set; }
    public int PurchaseInvoiceId { get; set; }
    public PurchaseInvoice? PurchaseInvoice { get; set; }
    public int? RelatedReturnNoteId { get; set; }
    public SupplierNote? RelatedReturnNote { get; set; }
    public string? SupplierDocumentNumber { get; set; }
    public DateTime DocumentDateUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public required string Reason { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public ICollection<SupplierNoteLine> Lines { get; } = new List<SupplierNoteLine>();

    // A supplier credit acknowledging a return must not reduce its balance a second time.
    public decimal PayableChange => Kind switch
    {
        SupplierNoteKind.PurchaseReturnDebit => -TotalAmount,
        SupplierNoteKind.SupplierCredit when RelatedReturnNoteId is null => -TotalAmount,
        SupplierNoteKind.SupplierDebit => TotalAmount,
        _ => 0
    };
    public int TaxSign => Kind switch
    {
        SupplierNoteKind.SupplierCredit => -1,
        SupplierNoteKind.SupplierDebit => 1,
        _ => 0 // Internal return requests are not supplier-issued GST credit notes.
    };
    public string KindLabel => Kind switch
    {
        SupplierNoteKind.PurchaseReturnDebit => "Return debit note",
        SupplierNoteKind.SupplierCredit => "Supplier credit note",
        _ => "Supplier debit note"
    };
}

public sealed class SupplierNoteLine
{
    public int Id { get; set; }
    public int SupplierNoteId { get; set; }
    public SupplierNote? SupplierNote { get; set; }
    public int PurchaseInvoiceLineId { get; set; }
    public PurchaseInvoiceLine? PurchaseInvoiceLine { get; set; }
    public int ProductId { get; set; }
    public required string ItemName { get; set; }
    public required string UnitCode { get; set; }
    public string? HsnSac { get; set; }
    public decimal Quantity { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal TotalAmount { get; set; }
}
