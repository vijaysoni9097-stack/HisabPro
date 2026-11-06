namespace HisabPro.Core.Accounting;

public static class ExpenseCategories
{
    public static IReadOnlyList<string> All { get; } =
    [
        "Freight / transport", "Employee salaries", "Gifts", "Rent", "Utilities",
        "Repairs & maintenance", "Office supplies", "Travel", "Other"
    ];
    public static IReadOnlyList<string> PaymentModes { get; } = ["Cash", "UPI", "Bank transfer", "Card"];
}

public sealed class BusinessExpense
{
    public int Id { get; set; }
    public Guid OperationId { get; set; }
    public required string ExpenseNumber { get; set; }
    public DateTime PaidAtUtc { get; set; }
    public required string Category { get; set; }
    public required string Payee { get; set; }
    public required string Description { get; set; }
    public decimal Amount { get; set; }
    public required string PaymentMode { get; set; }
    public string? PaymentReference { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsVoided { get; set; }
    public string? VoidReason { get; set; }
    public DateTime? VoidedAtUtc { get; set; }
}
