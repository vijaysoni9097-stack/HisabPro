namespace HisabPro.Core.Sales;

public sealed class CustomerPayment
{
    public int Id { get; set; }
    public Guid OperationId { get; set; }
    public required string PaymentNumber { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public required string CustomerName { get; set; }
    public required string PhoneNumber { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public decimal AmountReceived { get; set; }
    public decimal ChangeGiven { get; set; }
    public required string PaymentMode { get; set; }
    public int? SourceSalesInvoiceId { get; set; }
    public SalesInvoice? SourceSalesInvoice { get; set; }
    public ICollection<CustomerPaymentAllocation> FundedAllocations { get; } = new List<CustomerPaymentAllocation>();
    public ICollection<CustomerPaymentAllocation> AppliedAllocations { get; } = new List<CustomerPaymentAllocation>();
}

public sealed class CustomerPaymentAllocation
{
    public int Id { get; set; }
    // Funding can come from an earlier advance; settlement identifies when it was applied.
    public int FundingPaymentId { get; set; }
    public CustomerPayment? FundingPayment { get; set; }
    public int SettlementPaymentId { get; set; }
    public CustomerPayment? SettlementPayment { get; set; }
    public int SalesInvoiceId { get; set; }
    public SalesInvoice? SalesInvoice { get; set; }
    public decimal Amount { get; set; }
    public DateTime AppliedAtUtc { get; set; }
}
