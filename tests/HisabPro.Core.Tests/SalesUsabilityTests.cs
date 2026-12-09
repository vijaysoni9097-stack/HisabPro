using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class SalesUsabilityTests
{
    [Fact]
    public async Task CommonCashPaymentsHaveDistinctOutcomesForDebtPaymentChangeAndCredit()
    {
        using var fixture = new Fixture();
        var vm = await fixture.PrepareAsync(100);
        Assert.Equal("₹100.00", vm.CollectionAmountText);
        vm.AmountPaid = 25;
        Assert.Equal("Customer still owes", vm.PaymentOutcomeTitle);
        Assert.Equal("₹75.00", vm.PaymentOutcomeAmount);
        vm.AmountPaid = 100;
        Assert.Equal("Fully paid", vm.PaymentOutcomeTitle);
        Assert.Equal("₹100.00", vm.PaymentOutcomeAmount);
        vm.AmountPaid = 120;
        Assert.True(vm.HasExtraPayment);
        Assert.Equal("Change to give back", vm.PaymentOutcomeTitle);
        Assert.Equal("₹20.00", vm.PaymentOutcomeAmount);
        vm.KeepExtraAsCredit = true;
        Assert.Equal("Customer credit left", vm.PaymentOutcomeTitle);
        Assert.Equal("-₹20.00", vm.PaymentOutcomeAmount);
        Assert.Contains("next purchase", vm.ExtraPaymentExplanation);
        using var database = fixture.CreateDatabase();
        Assert.Empty(await database.SalesInvoices.ToListAsync());
        Assert.Empty(await database.CustomerPayments.ToListAsync());
    }

    [Fact]
    public async Task FullyPaidShowsDiscountedBillTotalIncludingGst()
    {
        using var fixture = new Fixture();
        var vm = await fixture.PrepareAsync(10);
        vm.ApplyGst = true;
        vm.Lines[0].DiscountPercent = 10;
        vm.Lines[0].GstRatePercent = 5;
        Assert.Equal(9.45m, vm.GrandTotal);

        vm.AmountPaid = 9.45m;
        Assert.Equal("Fully paid", vm.PaymentOutcomeTitle);
        Assert.Equal("₹9.45", vm.PaymentOutcomeAmount);
        Assert.Equal(0, vm.BalanceDue);

        vm.AmountPaid = 5;
        Assert.Equal("Customer still owes", vm.PaymentOutcomeTitle);
        Assert.Equal("₹4.45", vm.PaymentOutcomeAmount);
    }

    [Fact]
    public async Task FullyPaidShowsBillValueWhenCustomerCreditCoversThePayment()
    {
        using var fixture = new Fixture();
        await fixture.SeedBalancesAsync(0, 100);
        var vm = await fixture.PrepareAsync(100);
        Assert.Equal(0, vm.AmountPaid);
        Assert.Equal(100, vm.CustomerCreditApplied);
        Assert.Equal("Fully paid", vm.PaymentOutcomeTitle);
        Assert.Equal("₹100.00", vm.PaymentOutcomeAmount);
    }

    [Fact]
    public async Task OldBalanceAndCreditAreExplainedWithoutFalselyCallingExcludedDebtPaid()
    {
        using var fixture = new Fixture();
        await fixture.SeedBalancesAsync(50, 20);
        var vm = await fixture.PrepareAsync(100);
        Assert.Equal("₹130.00", vm.CollectionAmountText);
        Assert.Contains("₹100.00 this bill", vm.PaymentSummaryText);
        Assert.Contains("₹50.00 old balance", vm.PaymentSummaryText);
        Assert.Contains("₹20.00 customer credit", vm.PaymentSummaryText);
        vm.AmountPaid = 100;
        Assert.Equal("₹30.00", vm.PaymentOutcomeAmount);
        vm.IncludePreviousDues = false;
        vm.AmountPaid = 80;
        Assert.Equal("Customer still owes", vm.PaymentOutcomeTitle);
        Assert.Equal("₹50.00", vm.PaymentOutcomeAmount);
        Assert.Contains("Today's bill is paid", vm.PaymentOutcomeExplanation);
        vm.UseCustomerCredit = false;
        vm.AmountPaid = 100;
        Assert.Contains("-₹20.00", vm.SecondaryBalanceText);
        Assert.True(vm.HasSecondaryBalance);
    }

    [Fact]
    public async Task PayLaterIsAPaymentChoiceAndInvalidExtraPaymentDoesNotLookFullyPaid()
    {
        using var fixture = new Fixture();
        var vm = await fixture.PrepareAsync(100);
        vm.SelectedPaymentMethod = vm.PaymentMethodOptions.Single(method => method.Label == "Pay later");
        Assert.Equal("Credit", vm.SelectedPaymentMode);
        Assert.True(vm.IsPayLater);
        vm.AmountPaid = 10;
        Assert.Equal("Check the payment", vm.PaymentOutcomeTitle);
        Assert.Contains("Choose Cash", vm.PaymentOutcomeExplanation);
        vm.SelectedPaymentMode = "UPI";
        vm.AmountPaid = 120;
        Assert.Equal("Check the payment", vm.PaymentOutcomeTitle);
        Assert.Equal("₹20.00", vm.PaymentOutcomeAmount);
        vm.KeepExtraAsCredit = true;
        Assert.Equal("Customer credit left", vm.PaymentOutcomeTitle);
        Assert.Equal("-₹20.00", vm.PaymentOutcomeAmount);
    }

    [Fact]
    public async Task SeparateCustomerPaymentPreviewsCreditUsedOldBalanceAndExtraMoney()
    {
        using var fixture = new Fixture();
        await fixture.SeedBalancesAsync(50, 20);
        var vm = await fixture.PrepareAsync(100);
        Assert.Equal("Use customer credit", vm.AccountPaymentButtonText);
        Assert.True(vm.CanRecordCustomerPayment);
        Assert.Contains("₹30.00 will still be due", vm.AccountPaymentPreview);
        vm.AccountAmountReceived = 40;
        Assert.Equal("Save payment", vm.AccountPaymentButtonText);
        Assert.Contains("₹50.00 will pay the old balance", vm.AccountPaymentPreview);
        Assert.Contains("₹20.00 of customer credit", vm.AccountPaymentPreview);
        Assert.Contains("₹10.00 will be saved", vm.AccountPaymentPreview);
        vm.UseCustomerCredit = false;
        Assert.Contains("₹10.00 will still be due", vm.AccountPaymentPreview);
        vm.AccountAmountReceived = 0;
        Assert.False(vm.CanRecordCustomerPayment);
    }

    [Fact]
    public async Task BillSavedFeedbackSurvivesNoConsentReminderAndOpensTheSavedBill()
    {
        using var fixture = new Fixture();
        // Consent is false: this exercises the real no-send branch without any network message.
        var vm = await fixture.PrepareAsync(100, useRealNoSendBranch: true);
        vm.AmountPaid = 25;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.StartsWith("Bill ", vm.StatusMessage);
        Assert.Contains("Still to pay: ₹75.00", vm.StatusMessage);
        Assert.DoesNotContain("WhatsApp", vm.StatusMessage);
        Assert.True(vm.HasSavedInvoice);
        var id = vm.LastSavedInvoiceId;
        await vm.ViewSavedBillCommand.ExecuteAsync(null);
        Assert.Equal(id, vm.InvoiceDetails!.Id);
        vm.CloseInvoiceDetailsCommand.Execute(null);
        vm.CustomerPhoneNumber = "9876543210";
        vm.AccountAmountReceived = 75;
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.False(vm.HasSavedInvoice);
        using var database = fixture.CreateDatabase();
        Assert.Equal("Not sent", (await database.CustomerCreditNotes.SingleAsync()).NotificationStatus);
        Assert.Equal(0, (await database.CustomerCreditNotes.SingleAsync()).AmountDue);
    }

    [Fact]
    public async Task EmptyBillAndEmptyHistoryHaveClearNextStepsAndNoActiveSave()
    {
        using var fixture = new Fixture();
        var vm = new SalesViewModel(fixture.CreateDatabase, () => true, _ => Task.CompletedTask);
        await vm.LoadAsync();
        Assert.False(vm.CanSaveBill);
        Assert.False(vm.HasVisibleInvoices);
        Assert.Contains("first bill", vm.EmptyHistoryMessage);
        vm.HistorySearchText = "Missing bill";
        Assert.Contains("Try a customer", vm.EmptyHistoryMessage);
        vm.AddManualLineCommand.Execute(null);
        Assert.False(vm.CanSaveBill);
        Assert.Equal("Enter the item price", vm.PaymentOutcomeTitle);
        vm.Lines[0].UnitPrice = 100;
        Assert.True(vm.CanSaveBill);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public Fixture()
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            database.Customers.Add(new Customer { Id = 1, Name = "Customer", PhoneNumber = "+919876543210" });
            database.SaveChanges();
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<SalesViewModel> PrepareAsync(decimal total, bool useRealNoSendBranch = false)
        {
            var vm = useRealNoSendBranch ? new SalesViewModel(CreateDatabase, () => true)
                : new SalesViewModel(CreateDatabase, () => true, _ => Task.CompletedTask);
            await vm.LoadAsync();
            vm.CustomerPhoneNumber = "9876543210";
            vm.ApplyGst = false;
            vm.AddManualLineCommand.Execute(null);
            vm.Lines[0].UnitPrice = total;
            return vm;
        }
        public async Task SeedBalancesAsync(decimal due, decimal credit)
        {
            using var database = CreateDatabase();
            var invoice = new SalesInvoice { InvoiceNumber = "OLD", CustomerId = 1, CustomerName = "Customer",
                SellerStateCode = "", PlaceOfSupplyStateCode = "", GrandTotal = due, PaymentMode = "Credit" };
            database.SalesInvoices.Add(invoice);
            await database.SaveChangesAsync();
            using var transaction = await database.Database.BeginTransactionAsync();
            await CustomerAccountsService.PostAsync(database, await database.Customers.SingleAsync(), null,
                new CustomerPaymentRequest(Guid.NewGuid(), credit, "Cash", false, false, true, due, 0), DateTime.UtcNow);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        public void Dispose() => connection.Dispose();
    }
}
