using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public partial class SalesViewModel
{
    [ObservableProperty] private SalesInvoiceDetailsViewModel? invoiceDetails;
    public bool HasInvoiceDetails => InvoiceDetails is not null;
    partial void OnInvoiceDetailsChanged(SalesInvoiceDetailsViewModel? value) => OnPropertyChanged(nameof(HasInvoiceDetails));

    [RelayCommand]
    private async Task OpenInvoiceAsync(int invoiceId)
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = string.Empty;
        InvoiceDetails = null;
        IsInvoiceHistory = true;
        try
        {
            await using var database = createDatabase();
            var invoice = await database.SalesInvoices.AsNoTracking().Include(item => item.Lines)
                .SingleOrDefaultAsync(item => item.Id == invoiceId);
            if (invoice is null)
            {
                ErrorMessage = "This invoice is no longer available. Reopen Sales & billing to refresh history.";
                return;
            }
            var businessConfiguration = await database.BusinessConfigurations.AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == 1);
            var allocations = await database.CustomerPaymentAllocations.AsNoTracking()
                .Where(allocation => allocation.SalesInvoiceId == invoiceId ||
                    allocation.FundingPayment!.SourceSalesInvoiceId == invoiceId || allocation.SettlementPayment!.SourceSalesInvoiceId == invoiceId)
                .Include(allocation => allocation.FundingPayment).ThenInclude(payment => payment!.SourceSalesInvoice)
                .Include(allocation => allocation.SettlementPayment).ThenInclude(payment => payment!.SourceSalesInvoice)
                .Include(allocation => allocation.SalesInvoice).ToListAsync();
            var customerPayments = await database.CustomerPayments.AsNoTracking()
                .Where(payment => invoice.CustomerId != null && payment.CustomerId == invoice.CustomerId)
                .Include(payment => payment.FundedAllocations).ToListAsync();
            var sourcePayments = customerPayments.Where(payment => payment.SourceSalesInvoiceId == invoiceId).ToList();
            var currentCredit = customerPayments.Sum(payment => Math.Max(0,
                payment.AmountReceived - payment.FundedAllocations.Sum(allocation => allocation.Amount)));
            InvoiceDetails = new SalesInvoiceDetailsViewModel(invoice, allocations, CloseInvoiceDetailsCommand, sourcePayments,
                id => new AsyncRelayCommand(() => OpenInvoiceAsync(id)), currentCredit, businessConfiguration);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            ErrorMessage = $"Could not open invoice details: {exception.Message}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void CloseInvoiceDetails() => InvoiceDetails = null;
}
