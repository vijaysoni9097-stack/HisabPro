namespace HisabPro.Core.Sales;

public sealed class Customer
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? ContactPerson { get; set; }
    public string? Gstin { get; set; }
    public string? PhoneNumber { get; set; }
    public string? AlternatePhoneNumber { get; set; }
    public bool HasWhatsAppConsent { get; set; }
    public string? EmailAddress { get; set; }
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? StateCode { get; set; }
    public string? PostalCode { get; set; }
    public decimal CreditLimit { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
