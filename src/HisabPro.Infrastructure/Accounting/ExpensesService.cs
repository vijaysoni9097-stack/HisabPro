using HisabPro.Core.Accounting;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Infrastructure.Accounting;

public sealed record ExpenseRequest(Guid OperationId, DateTime PaidAtUtc, string Category, string Payee,
    string Description, decimal Amount, string PaymentMode, string? PaymentReference);

public sealed class ExpensesService(Func<HisabProDbContext> createDatabase, Func<bool>? canWrite = null)
{
    public async Task<BusinessExpense> RecordAsync(ExpenseRequest request)
    {
        EnsureCanWrite();
        if (request.OperationId == Guid.Empty || request.PaidAtUtc.Kind != DateTimeKind.Utc ||
            request.PaidAtUtc.ToLocalTime().Date > DateTime.Today)
            throw new InvalidOperationException("Choose a valid payment date that is not in the future.");
        if (!ExpenseCategories.All.Contains(request.Category) || !ExpenseCategories.PaymentModes.Contains(request.PaymentMode))
            throw new InvalidOperationException("Choose an expense category and payment method.");
        if (string.IsNullOrWhiteSpace(request.Payee) || request.Payee.Trim().Length > 200 ||
            string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length > 1000 ||
            request.PaymentReference?.Trim().Length > 120)
            throw new InvalidOperationException("Enter the payee (up to 200 characters), purpose (up to 1,000), and a reference of at most 120 characters.");
        if (request.Amount <= 0 || request.Amount > 100000000 || GstCalculator.RoundCurrency(request.Amount) != request.Amount)
            throw new InvalidOperationException("Enter an expense amount greater than zero with at most 2 decimal places.");
        await using var database = createDatabase();
        await using var transaction = await database.Database.BeginTransactionAsync();
        var existing = await database.BusinessExpenses.SingleOrDefaultAsync(expense => expense.OperationId == request.OperationId);
        if (existing is not null) return existing;
        var sequence = (await database.BusinessExpenses.MaxAsync(expense => (int?)expense.Id) ?? 0) + 1;
        var expense = new BusinessExpense
        {
            OperationId = request.OperationId, ExpenseNumber = $"EXP-{request.PaidAtUtc:yyyy}-{sequence:000000}",
            PaidAtUtc = request.PaidAtUtc, Category = request.Category, Payee = request.Payee.Trim(),
            Description = request.Description.Trim(), Amount = request.Amount, PaymentMode = request.PaymentMode,
            PaymentReference = string.IsNullOrWhiteSpace(request.PaymentReference) ? null : request.PaymentReference.Trim()
        };
        database.BusinessExpenses.Add(expense);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        return expense;
    }

    public async Task VoidAsync(int expenseId, string reason)
    {
        EnsureCanWrite();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new InvalidOperationException("Enter a reason to void the expense (up to 1,000 characters).");
        await using var database = createDatabase();
        var expense = await database.BusinessExpenses.SingleOrDefaultAsync(item => item.Id == expenseId)
            ?? throw new InvalidOperationException("Select a recorded expense.");
        if (expense.IsVoided) throw new InvalidOperationException("This expense has already been voided.");
        expense.IsVoided = true;
        expense.VoidReason = reason.Trim();
        expense.VoidedAtUtc = DateTime.UtcNow;
        await database.SaveChangesAsync();
    }

    private void EnsureCanWrite()
    {
        if (!(canWrite?.Invoke() ?? LicenseRuntime.CanWrite))
            throw new InvalidOperationException(LicenseRuntime.ReadOnlyMessage);
    }
}
