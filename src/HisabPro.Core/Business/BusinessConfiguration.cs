namespace HisabPro.Core.Business;

public sealed class BusinessConfiguration
{
    public int Id { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string? TradeName { get; set; }
    public string? OwnerName { get; set; }
    public string? Gstin { get; set; }
    public string? PhoneNumber { get; set; }
    public string? AlternatePhoneNumber { get; set; }
    public string? EmailAddress { get; set; }
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? StateCode { get; set; }
    public string? PostalCode { get; set; }
    public int FinancialYearStartMonth { get; set; } = 4;
    public string SalesInvoicePrefix { get; set; } = "HP";
    public string PurchaseNumberPrefix { get; set; } = "PUR";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
