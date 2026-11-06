using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Infrastructure.Sales;

public sealed record CustomerAccountBalance(decimal Outstanding, decimal Advance);
public sealed record CustomerPaymentRequest(Guid OperationId, decimal AmountReceived, string PaymentMode,
    bool IncludePreviousDues, bool UseAdvance, bool KeepExtraAsAdvance,
    decimal ExpectedOutstanding, decimal ExpectedAdvance);
public sealed record CustomerPaymentResult(CustomerPayment? Payment, decimal Change, decimal AdvanceAdded, decimal AdvanceUsed);

public static class CustomerAccountsService
{
    public static async Task<Dictionary<int, CustomerAccountBalance>> LoadBalancesAsync(HisabProDbContext database)
    {
        var invoices = await database.SalesInvoices.AsNoTracking().Where(invoice => invoice.CustomerId != null)
            .Select(invoice => new { invoice.CustomerId, invoice.GrandTotal, invoice.AmountPaid }).ToListAsync();
        var payments = await database.CustomerPayments.AsNoTracking().Include(payment => payment.FundedAllocations).ToListAsync();
        var dues = invoices.GroupBy(invoice => invoice.CustomerId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(invoice => Math.Max(0, invoice.GrandTotal - invoice.AmountPaid)));
        var advances = payments.GroupBy(payment => payment.CustomerId)
            .ToDictionary(group => group.Key, group => group.Sum(Available));
        return dues.Keys.Concat(advances.Keys).Distinct().ToDictionary(id => id,
            id => new CustomerAccountBalance(dues.GetValueOrDefault(id), advances.GetValueOrDefault(id)));
    }

    // All invoice, stock, receipt and allocation changes share the caller's transaction.
    public static async Task<CustomerPaymentResult> PostAsync(HisabProDbContext database, Customer customer,
        SalesInvoice? newInvoice, CustomerPaymentRequest request, DateTime receivedAtUtc)
    {
        if (database.Database.CurrentTransaction is null) throw new InvalidOperationException("Save customer payments in a transaction.");
        if (request.OperationId == Guid.Empty || request.AmountReceived < 0 || request.AmountReceived != GstCalculator.RoundCurrency(request.AmountReceived))
            throw new InvalidOperationException("Enter a non-negative payment with at most two decimal places.");
        if (request.PaymentMode is not ("Cash" or "UPI" or "Card" or "Bank transfer" or "Credit") ||
            (request.PaymentMode == "Credit" && request.AmountReceived > 0))
            throw new InvalidOperationException("Choose Cash, UPI, Card or Bank transfer for money received.");
        if (newInvoice is not null && (newInvoice.Customer != customer || newInvoice.AmountPaid != 0))
            throw new InvalidOperationException("The new invoice must belong to this customer and have no payment posted yet.");

        var existing = await database.CustomerPayments.Include(payment => payment.AppliedAllocations)
            .SingleOrDefaultAsync(payment => payment.OperationId == request.OperationId);
        if (existing is not null)
        {
            if (newInvoice is not null || existing.CustomerId != customer.Id ||
                existing.AmountReceived + existing.ChangeGiven != request.AmountReceived || existing.PaymentMode != request.PaymentMode)
                throw new InvalidOperationException("This payment has already been recorded. Refresh history before creating another invoice.");
            return Result(existing);
        }

        var newInvoiceId = newInvoice?.Id ?? 0;
        var invoices = await database.SalesInvoices.Where(invoice => invoice.CustomerId == customer.Id && invoice.Id != newInvoiceId)
            .OrderBy(invoice => invoice.IssuedAtUtc).ThenBy(invoice => invoice.Id).ToListAsync();
        var open = invoices.Where(invoice => invoice.GrandTotal > invoice.AmountPaid).ToList();
        var funds = await database.CustomerPayments.Where(payment => payment.CustomerId == customer.Id)
            .Include(payment => payment.FundedAllocations).OrderBy(payment => payment.ReceivedAtUtc).ThenBy(payment => payment.Id).ToListAsync();
        var outstanding = open.Sum(invoice => invoice.GrandTotal - invoice.AmountPaid);
        var advance = funds.Sum(Available);
        if (outstanding != request.ExpectedOutstanding || advance != request.ExpectedAdvance)
            throw new InvalidOperationException("The customer's balance changed. Select Refresh balance, then review the payment.");
        var targets = request.IncludePreviousDues ? open : new List<SalesInvoice>();
        if (newInvoice is not null) targets.Add(newInvoice);
        var totalDue = targets.Sum(invoice => invoice.GrandTotal - invoice.AmountPaid);
        var advanceToUse = request.UseAdvance ? Math.Min(advance, totalDue) : 0;
        var cashNeeded = totalDue - advanceToUse;
        if (!request.KeepExtraAsAdvance && request.PaymentMode != "Cash" && request.AmountReceived > cashNeeded)
            throw new InvalidOperationException("Payment exceeds the amount due. Choose to keep the extra as customer advance, or reduce the payment.");
        var netReceived = request.KeepExtraAsAdvance ? request.AmountReceived : Math.Min(request.AmountReceived, cashNeeded);
        var change = request.AmountReceived - netReceived;
        if (netReceived == 0 && advanceToUse == 0)
        {
            if (newInvoice is null) throw new InvalidOperationException("Enter a payment or apply available advance to an unpaid balance.");
            return new(null, change, 0, 0);
        }
        var nextId = (await database.CustomerPayments.Select(payment => (int?)payment.Id).MaxAsync() ?? 0) + 1;
        var settlement = new CustomerPayment
        {
            OperationId = request.OperationId, PaymentNumber = $"PAY-{receivedAtUtc:yyyy}-{nextId:000000}",
            Customer = customer, CustomerName = customer.Name, PhoneNumber = customer.PhoneNumber ?? string.Empty,
            ReceivedAtUtc = receivedAtUtc, AmountReceived = netReceived, ChangeGiven = change,
            PaymentMode = request.PaymentMode, SourceSalesInvoice = newInvoice
        };
        database.CustomerPayments.Add(settlement);
        var notes = await database.CustomerCreditNotes.Where(note => note.CustomerId == customer.Id).ToListAsync();
        void Allocate(CustomerPayment funding, decimal budget)
        {
            foreach (var invoice in targets)
            {
                var amount = Math.Min(budget, Math.Max(0, invoice.GrandTotal - invoice.AmountPaid));
                if (amount <= 0) continue;
                database.CustomerPaymentAllocations.Add(new CustomerPaymentAllocation
                {
                    FundingPayment = funding, SettlementPayment = settlement, SalesInvoice = invoice,
                    Amount = amount, AppliedAtUtc = receivedAtUtc
                });
                invoice.AmountPaid += amount;
                if (invoice.AmountPaid == invoice.GrandTotal) invoice.SettledAtUtc = receivedAtUtc;
                var note = notes.SingleOrDefault(item => item.SalesInvoiceId == invoice.Id);
                if (note is not null)
                {
                    note.AmountDue = Math.Max(0, invoice.GrandTotal - invoice.AmountPaid);
                    if (note.AmountDue == 0) note.SettledAtUtc = receivedAtUtc;
                }
                budget -= amount;
                if (budget == 0) break;
            }
        }
        var remainingAdvance = advanceToUse;
        foreach (var funding in funds)
        {
            var amount = Math.Min(remainingAdvance, Available(funding));
            Allocate(funding, amount);
            remainingAdvance -= amount;
            if (remainingAdvance == 0) break;
        }
        Allocate(settlement, Math.Min(netReceived, cashNeeded));
        return new(settlement, change, netReceived - Math.Min(netReceived, cashNeeded), advanceToUse);
    }

    private static decimal Available(CustomerPayment payment) => Math.Max(0, payment.AmountReceived - payment.FundedAllocations.Sum(allocation => allocation.Amount));
    private static CustomerPaymentResult Result(CustomerPayment payment) => new(payment, payment.ChangeGiven,
        payment.AmountReceived - payment.AppliedAllocations.Where(allocation => allocation.FundingPaymentId == payment.Id).Sum(allocation => allocation.Amount),
        payment.AppliedAllocations.Where(allocation => allocation.FundingPaymentId != payment.Id).Sum(allocation => allocation.Amount));
}
