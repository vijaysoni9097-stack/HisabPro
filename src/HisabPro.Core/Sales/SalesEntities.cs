namespace HisabPro.Core.Sales;

public sealed class SalesInvoice
{
    public int Id { get; set; }
    public required string InvoiceNumber { get; set; }
    public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;
    public required string CustomerName { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string? CustomerPhoneNumber { get; set; }
    public string? CustomerGstin { get; set; }
    public required string SellerStateCode { get; set; }
    public required string PlaceOfSupplyStateCode { get; set; }
    public bool PricesIncludeGst { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal CgstAmount { get; set; }
    public decimal SgstAmount { get; set; }
    public decimal IgstAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal AmountPaid { get; set; }
    public DateTime? SettledAtUtc { get; set; }
    public required string PaymentMode { get; set; }
    public ICollection<SalesInvoiceLine> Lines { get; } = new List<SalesInvoiceLine>();
}

public sealed class CustomerCreditNote
{
    public int Id { get; set; }
    public int SalesInvoiceId { get; set; }
    public int CustomerId { get; set; }
    public required string CustomerName { get; set; }
    public required string PhoneNumber { get; set; }
    public decimal AmountDue { get; set; }
    public decimal OriginalAmountDue { get; set; }
    public DateTime? SettledAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string NotificationStatus { get; set; } = "Pending";
    public DateTime? LastNotificationAttemptAtUtc { get; set; }
    public string? WhatsAppMessageId { get; set; }
    public string? LastNotificationError { get; set; }
    public SalesInvoice? SalesInvoice { get; set; }
    public Customer? Customer { get; set; }
}

public sealed class SalesInvoiceLine
{
    public int Id { get; set; }
    public int SalesInvoiceId { get; set; }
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
    public SalesInvoice? Invoice { get; set; }
}

public sealed record GstLineAmounts(
    decimal GrossAmount,
    decimal DiscountAmount,
    decimal TaxableAmount,
    decimal CgstAmount,
    decimal SgstAmount,
    decimal IgstAmount,
    decimal TotalAmount);

public static class GstCalculator
{
    public static GstLineAmounts CalculateLine(
        decimal quantity,
        decimal unitPrice,
        decimal discountPercent,
        decimal gstRatePercent,
        bool pricesIncludeGst,
        bool isInterstate)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be greater than zero.");
        }

        if (unitPrice < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "Unit price cannot be negative.");
        }

        if (discountPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(discountPercent), "Discount must be between 0 and 100 percent.");
        }

        if (gstRatePercent < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gstRatePercent), "GST rate cannot be negative.");
        }

        var grossAmount = RoundCurrency(quantity * unitPrice);
        var discountAmount = RoundCurrency(grossAmount * discountPercent / 100m);
        var amountAfterDiscount = grossAmount - discountAmount;
        var taxableAmount = pricesIncludeGst && gstRatePercent > 0
            ? RoundCurrency(amountAfterDiscount / (1m + gstRatePercent / 100m))
            : RoundCurrency(amountAfterDiscount);
        var totalTax = pricesIncludeGst
            ? RoundCurrency(amountAfterDiscount - taxableAmount)
            : RoundCurrency(taxableAmount * gstRatePercent / 100m);
        var cgstAmount = isInterstate ? 0m : RoundCurrency(totalTax / 2m);
        var sgstAmount = isInterstate ? 0m : totalTax - cgstAmount;
        var igstAmount = isInterstate ? totalTax : 0m;
        var totalAmount = pricesIncludeGst
            ? amountAfterDiscount
            : taxableAmount + totalTax;

        return new GstLineAmounts(
            grossAmount,
            discountAmount,
            taxableAmount,
            cgstAmount,
            sgstAmount,
            igstAmount,
            RoundCurrency(totalAmount));
    }

    public static decimal RoundCurrency(decimal amount) =>
        decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
