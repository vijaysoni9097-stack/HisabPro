using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class SalesInvoiceDetailsTests
{
    [Fact]
    public async Task HistoryClickShowsSavedInvoiceBreakupIncludingSnapshotsInReadOnlyMode()
    {
        using var fixture = new InvoiceFixture(canWrite: false);
        using (var database = fixture.CreateDatabase())
        {
            var product = new Product { Name = "Renamed catalog item", Sku = "ITEM-1", BaseUnitCode = "pack",
                SellingPrice = 500, GstRatePercent = 5, Category = new ProductCategory { Name = "General" } };
            var invoice = new SalesInvoice
            {
                InvoiceNumber = "HISTORICAL", CustomerId = 1, CustomerName = "Original customer",
                CustomerPhoneNumber = "+919876543210", CustomerGstin = "27ABCDE1234F1Z5", SellerStateCode = "27",
                PlaceOfSupplyStateCode = "27", PricesIncludeGst = false, TaxableAmount = 230, DiscountAmount = 20,
                CgstAmount = 16.2m, SgstAmount = 16.2m, GrandTotal = 262.4m, AmountPaid = 70, PaymentMode = "Cash"
            };
            invoice.Lines.Add(new SalesInvoiceLine { ItemName = "Original catalog name",
                UnitCode = "each", HsnSac = "8536", Quantity = 2, UnitPrice = 100, DiscountPercent = 10,
                GstRatePercent = 18, TaxableAmount = 180, CgstAmount = 16.2m, SgstAmount = 16.2m, LineTotal = 212.4m });
            invoice.Lines.Add(new SalesInvoiceLine { ItemName = "Manual service", UnitCode = "service", Quantity = 1,
                UnitPrice = 50, TaxableAmount = 50, LineTotal = 50 });
            database.Products.Add(product);
            database.SalesInvoices.Add(invoice);
            await database.SaveChangesAsync();
            invoice.Lines.First().ProductId = product.Id;
            var customer = await database.Customers.SingleAsync();
            customer.Name = "Renamed customer";
            customer.PhoneNumber = "+918765432109";
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentInvoices).OpenCommand).ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.False(vm.IsBusy);
        Assert.True(vm.HasInvoiceDetails);
        var details = vm.InvoiceDetails!;
        Assert.Equal("HISTORICAL", details.InvoiceNumber);
        Assert.Equal("Original customer", details.CustomerName);
        Assert.Equal("+919876543210", details.PhoneNumber);
        Assert.Equal("27ABCDE1234F1Z5", details.CustomerGstin);
        Assert.Equal("27", details.SellerStateCode);
        Assert.Equal("27", details.PlaceOfSupplyStateCode);
        Assert.Equal(2, details.Items.Count);
        var item = details.Items[0];
        Assert.Equal("Original catalog name", item.ItemName);
        Assert.Equal("each", item.UnitCode);
        Assert.Equal("8536", item.HsnSac);
        Assert.Equal(2, item.Quantity);
        Assert.Equal(100, item.UnitPrice);
        Assert.Equal(10, item.DiscountPercent);
        Assert.Equal(18, item.GstRatePercent);
        Assert.Equal(180, item.TaxableAmount);
        Assert.Equal(212.4m, item.LineTotal);
        Assert.Equal(230, details.TaxableAmount);
        Assert.Equal(20, details.DiscountAmount);
        Assert.Equal(32.4m, details.TotalGst);
        Assert.Equal(262.4m, details.GrandTotal);
        Assert.Equal(70, details.AmountPaid);
        Assert.Equal(192.4m, details.BalanceDue);
        Assert.Equal("Partially paid", details.PaymentStatus);
        Assert.Equal(70, Assert.Single(details.Payments).Amount);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.CustomerPayments.ToListAsync());
        Assert.Empty(await saved.StockMovements.ToListAsync());
        Assert.Equal(70, (await saved.SalesInvoices.SingleAsync()).AmountPaid);
    }

    [Fact]
    public async Task DetailNavigationKeepsDraftCustomerLinesPaymentAndHistorySearch()
    {
        using var fixture = new InvoiceFixture();
        await fixture.AddInvoiceAsync("OLD-1");
        await fixture.AddInvoiceAsync("OLD-2");
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "8765432109";
        vm.CustomerName = "Draft customer";
        vm.ApplyGst = false;
        vm.AddManualLineCommand.Execute(null);
        var draft = Assert.Single(vm.Lines);
        draft.ItemName = "Unfinished new sale";
        draft.Quantity = 2;
        draft.UnitPrice = 50;
        vm.AmountPaid = 25;
        vm.HistorySearchText = "OLD-2";
        vm.ShowInvoiceHistoryCommand.Execute(null);
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentInvoices).OpenCommand).ExecuteAsync(null);
        Assert.Equal("OLD-2", vm.InvoiceDetails!.InvoiceNumber);
        vm.InvoiceDetails.CloseCommand.Execute(null);
        Assert.False(vm.HasInvoiceDetails);
        Assert.True(vm.IsInvoiceHistory);
        Assert.Equal("OLD-2", vm.HistorySearchText);
        Assert.Equal("OLD-2", Assert.Single(vm.RecentInvoices).InvoiceNumber);
        vm.ShowInvoiceEditorCommand.Execute(null);
        Assert.Equal("Draft customer", vm.CustomerName);
        Assert.Equal("8765432109", vm.CustomerPhoneNumber);
        Assert.False(vm.ApplyGst);
        Assert.Same(draft, Assert.Single(vm.Lines));
        Assert.Equal(2, draft.Quantity);
        Assert.Equal(50, draft.UnitPrice);
        Assert.Equal(25, vm.AmountPaid);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(2, await saved.SalesInvoices.CountAsync());
        Assert.Empty(await saved.CustomerPayments.ToListAsync());
    }

    [Fact]
    public async Task DetailPaymentsShowOnlyAmountsAppliedToThisInvoiceAndIdentifyAdvanceFunding()
    {
        using var fixture = new InvoiceFixture();
        var id = await fixture.AddInvoiceAsync("ADJUSTED", 150, 20);
        var fundedAt = DateTime.UtcNow.AddDays(-3);
        var appliedAt = DateTime.UtcNow;
        await fixture.PostPaymentAsync(100, includeDues: false, at: fundedAt);
        await fixture.PostPaymentAsync(40, includeDues: true, at: appliedAt);
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentCreditNotes).OpenInvoiceCommand).ExecuteAsync(null);
        var details = vm.InvoiceDetails!;
        Assert.Equal(id, details.Id);
        Assert.Equal("Paid", details.PaymentStatus);
        Assert.Equal(0, details.BalanceDue);
        Assert.StartsWith("Cleared ", details.ClearanceLabel);
        Assert.Equal(3, details.Payments.Count);
        Assert.Equal(150, details.Payments.Sum(payment => payment.Amount));
        Assert.Equal(20, details.Payments[0].Amount);
        Assert.Null(details.Payments[0].AppliedAtUtc);
        var advance = details.Payments.Single(payment => payment.PaymentMode == "Customer advance");
        Assert.Equal(100, advance.Amount);
        Assert.Equal(appliedAt, advance.AppliedAtUtc);
        Assert.Contains("Advance from PAY-", advance.Description);
        Assert.Contains(fundedAt.ToLocalTime().ToString("dd MMM yyyy HH:mm"), advance.Description);
        var receiptApplied = details.Payments.Last();
        Assert.Equal(30, receiptApplied.Amount); // Receipt was 40; the remaining 10 is customer advance.
        Assert.Equal("Cash", receiptApplied.PaymentMode);
        using var saved = fixture.CreateDatabase();
        var balance = (await CustomerAccountsService.LoadBalancesAsync(saved))[1];
        Assert.Equal(10, balance.Advance);
    }

    [Fact]
    public async Task ReopeningInvoiceReadsLatestPaymentAndClearance()
    {
        using var fixture = new InvoiceFixture();
        var id = await fixture.AddInvoiceAsync("LATEST");
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        var row = Assert.Single(vm.RecentInvoices);
        await ((IAsyncRelayCommand)row.OpenCommand).ExecuteAsync(null);
        Assert.Equal(100, vm.InvoiceDetails!.BalanceDue);
        Assert.False(vm.InvoiceDetails.HasPayments);
        vm.CloseInvoiceDetailsCommand.Execute(null);
        await fixture.PostPaymentAsync(100, includeDues: true, at: DateTime.UtcNow);
        await ((IAsyncRelayCommand)row.OpenCommand).ExecuteAsync(null);
        Assert.Equal(id, vm.InvoiceDetails!.Id);
        Assert.Equal(0, vm.InvoiceDetails.BalanceDue);
        Assert.Equal(100, vm.InvoiceDetails.AmountPaid);
        Assert.Equal(100, Assert.Single(vm.InvoiceDetails.Payments).Amount);
        Assert.StartsWith("Cleared ", vm.InvoiceDetails.ClearanceLabel);
    }

    [Fact]
    public async Task RemovedInvoiceShowsErrorWithoutDisplayingAnotherInvoice()
    {
        using var fixture = new InvoiceFixture();
        var id = await fixture.AddInvoiceAsync("REMOVED");
        await fixture.AddInvoiceAsync("STILL-HERE");
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        var row = vm.RecentInvoices.Single(invoice => invoice.InvoiceNumber == "REMOVED");
        await ((IAsyncRelayCommand)row.OpenCommand).ExecuteAsync(null);
        Assert.Equal("REMOVED", vm.InvoiceDetails!.InvoiceNumber);
        vm.CloseInvoiceDetailsCommand.Execute(null);
        using (var database = fixture.CreateDatabase())
        {
            database.SalesInvoices.Remove((await database.SalesInvoices.FindAsync(id))!);
            await database.SaveChangesAsync();
        }
        await ((IAsyncRelayCommand)row.OpenCommand).ExecuteAsync(null);
        Assert.Contains("no longer available", vm.ErrorMessage);
        Assert.False(vm.HasInvoiceDetails);
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsInvoiceHistory);
    }

    [Fact]
    public async Task LegacyHeaderWithoutItemsDoesNotInventItemOrPaymentData()
    {
        using var fixture = new InvoiceFixture();
        var id = await fixture.AddInvoiceAsync("HEADER-ONLY", includeItems: false);
        var vm = fixture.ViewModel;
        await vm.OpenInvoiceCommand.ExecuteAsync(id);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.False(vm.InvoiceDetails!.HasItems);
        Assert.False(vm.InvoiceDetails.HasPayments);
        Assert.Equal("Not recorded", vm.InvoiceDetails.CustomerGstin);
        Assert.Equal(100, vm.InvoiceDetails.GrandTotal);
        Assert.Equal("Unpaid", vm.InvoiceDetails.PaymentStatus);
    }

    [Fact]
    public async Task CreditIsNegativeOnReceivingInvoiceAndLinkedBackToTheOriginatingInvoice()
    {
        using var fixture = new InvoiceFixture();
        var sourceId = await fixture.CreateSaleAsync(100, 160, keepExtra: true);
        var vm = fixture.ViewModel;
        await vm.OpenInvoiceCommand.ExecuteAsync(sourceId);
        Assert.Equal(60, vm.InvoiceDetails!.CreditCreated);
        Assert.Equal(-60, vm.InvoiceDetails.CreditCreatedBalance);
        Assert.Equal(-60, vm.InvoiceDetails.CreditBalance);
        Assert.Equal(0, vm.InvoiceDetails.BalanceDue);
        var targetId = await fixture.CreateSaleAsync(80, 20);
        await vm.OpenInvoiceCommand.ExecuteAsync(targetId);
        var target = vm.InvoiceDetails!;
        Assert.Equal(80, target.GrandTotal);
        Assert.Equal(-60, target.CreditDeduction);
        Assert.Equal(20, target.AmountAfterCredit);
        Assert.Equal(20, target.OtherPaymentsApplied);
        Assert.Equal(-20, target.PaymentDeduction);
        Assert.Equal(0, target.BalanceDue);
        Assert.Equal(80, target.AmountPaid);
        var credit = target.Payments.Single(payment => payment.IsCustomerCredit);
        Assert.Equal(-60, credit.DisplayAmount);
        Assert.True(credit.HasRelatedInvoice);
        Assert.Contains("Credit from invoice", credit.Description);
        await ((IAsyncRelayCommand)credit.OpenInvoiceCommand!).ExecuteAsync(null);
        var source = vm.InvoiceDetails!;
        Assert.Equal(sourceId, source.Id);
        Assert.Equal(60, source.CreditUsedElsewhere);
        Assert.Equal(0, source.CreditRemaining);
        var adjustment = Assert.Single(source.OtherInvoiceAdjustments);
        Assert.Equal(target.InvoiceNumber, adjustment.InvoiceNumber);
        Assert.Equal(-60, adjustment.DisplayAmount);
        await ((IAsyncRelayCommand)adjustment.OpenInvoiceCommand).ExecuteAsync(null);
        Assert.Equal(targetId, vm.InvoiceDetails!.Id);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(2, await saved.SalesInvoices.CountAsync());
        Assert.Equal(2, await saved.CustomerPayments.CountAsync());
        Assert.Equal(3, await saved.CustomerPaymentAllocations.CountAsync());
        Assert.Equal(180, (await saved.SalesInvoices.ToListAsync()).Sum(invoice => invoice.GrandTotal));
        Assert.Equal(180, (await saved.CustomerPayments.ToListAsync()).Sum(payment => payment.AmountReceived));
        var readOnly = new SalesViewModel(fixture.CreateDatabase, () => false, _ => Task.CompletedTask);
        await readOnly.OpenInvoiceCommand.ExecuteAsync(sourceId);
        await ((IAsyncRelayCommand)readOnly.InvoiceDetails!.OtherInvoiceAdjustments.Single().OpenInvoiceCommand).ExecuteAsync(null);
        Assert.Equal(targetId, readOnly.InvoiceDetails!.Id);
    }

    [Fact]
    public async Task PartialCreditUseRetainsNegativeRemainingCreditAndListsEachDestination()
    {
        using var fixture = new InvoiceFixture();
        var sourceId = await fixture.CreateSaleAsync(100, 200, keepExtra: true);
        var firstTarget = await fixture.CreateSaleAsync(40, 0);
        var vm = fixture.ViewModel;
        await vm.OpenInvoiceCommand.ExecuteAsync(sourceId);
        Assert.Equal(-100, vm.InvoiceDetails!.CreditCreatedBalance);
        Assert.Equal(40, vm.InvoiceDetails.CreditUsedElsewhere);
        Assert.Equal(-60, vm.InvoiceDetails.CreditBalance);
        Assert.Equal(-60, vm.InvoiceDetails.CurrentCustomerCreditBalance);
        var history = vm.RecentInvoices.Single(invoice => invoice.InvoiceNumber == vm.InvoiceDetails.InvoiceNumber);
        Assert.True(history.HasCreditBalance);
        Assert.Equal(-60, history.CreditBalance);
        var secondTarget = await fixture.CreateSaleAsync(30, 0);
        await vm.OpenInvoiceCommand.ExecuteAsync(sourceId);
        Assert.Equal(70, vm.InvoiceDetails!.CreditUsedElsewhere);
        Assert.Equal(-30, vm.InvoiceDetails.CreditBalance);
        Assert.Equal(2, vm.InvoiceDetails.OtherInvoiceAdjustments.Count);
        await vm.OpenInvoiceCommand.ExecuteAsync(firstTarget);
        Assert.Equal(-40, vm.InvoiceDetails!.CreditDeduction);
        Assert.Equal(0, vm.InvoiceDetails.AmountAfterCredit);
        await vm.OpenInvoiceCommand.ExecuteAsync(secondTarget);
        Assert.Equal(-30, vm.InvoiceDetails!.CreditDeduction);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(30, (await CustomerAccountsService.LoadBalancesAsync(saved))[1].Advance);
    }

    [Fact]
    public async Task PaymentOfPreviousDuesDuringNewBillingIsVisibleOnBothInvoices()
    {
        using var fixture = new InvoiceFixture();
        var oldId = await fixture.CreateSaleAsync(100, 0);
        var newId = await fixture.CreateSaleAsync(60, 160);
        var vm = fixture.ViewModel;
        await vm.OpenInvoiceCommand.ExecuteAsync(newId);
        var newDetails = vm.InvoiceDetails!;
        Assert.Equal(60, newDetails.GrandTotal);
        Assert.Equal(60, newDetails.OtherPaymentsApplied);
        Assert.Equal(0, newDetails.CreditApplied);
        Assert.Equal(0, newDetails.CreditCreated);
        var adjustment = Assert.Single(newDetails.OtherInvoiceAdjustments);
        Assert.Equal(-100, adjustment.DisplayAmount);
        Assert.Contains("Previous dues", adjustment.Description);
        await ((IAsyncRelayCommand)adjustment.OpenInvoiceCommand).ExecuteAsync(null);
        Assert.Equal(oldId, vm.InvoiceDetails!.Id);
        var payment = Assert.Single(vm.InvoiceDetails.Payments);
        Assert.Equal(100, payment.Amount);
        Assert.Contains(newDetails.InvoiceNumber, payment.Description);
        Assert.True(payment.HasRelatedInvoice);
        await ((IAsyncRelayCommand)payment.OpenInvoiceCommand!).ExecuteAsync(null);
        Assert.Equal(newId, vm.InvoiceDetails!.Id);
    }

    [Fact]
    public async Task StandaloneAdvanceShowsNegativeCreditWithoutAnInventedSourceInvoice()
    {
        using var fixture = new InvoiceFixture();
        await fixture.PostPaymentAsync(100, includeDues: false, at: DateTime.UtcNow.AddDays(-1));
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "9876543210";
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[0].UnitPrice = 60;
        Assert.Equal(-60, vm.CustomerCreditDeduction);
        Assert.Equal(-100, vm.AvailableCustomerCreditBalance);
        Assert.Equal(-40, vm.CreditBalanceAfterPayment);
        vm.UseCustomerCredit = false;
        Assert.Equal(0, vm.CustomerCreditDeduction);
        Assert.Equal(60, vm.TotalToCollect);
        vm.UseCustomerCredit = true;
        vm.ApplyGst = false;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentInvoices).OpenCommand).ExecuteAsync(null);
        Assert.Equal(-60, vm.InvoiceDetails!.CreditDeduction);
        Assert.Equal(-40, vm.InvoiceDetails.CurrentCustomerCreditBalance);
        Assert.False(vm.InvoiceDetails.HasCreditCreated);
        var payment = Assert.Single(vm.InvoiceDetails.Payments);
        Assert.False(payment.HasRelatedInvoice);
        Assert.Null(payment.RelatedInvoiceNumber);
        Assert.Equal(-60, payment.DisplayAmount);
    }

    [Fact]
    public async Task CurrentAvailableCreditDoesNotRewriteAnOlderPaidInvoice()
    {
        using var fixture = new InvoiceFixture();
        var id = await fixture.AddInvoiceAsync("LEGACY", 100, 100);
        await fixture.PostPaymentAsync(200, includeDues: false, at: DateTime.UtcNow);
        var vm = fixture.ViewModel;
        await vm.OpenInvoiceCommand.ExecuteAsync(id);
        Assert.Equal(-200, vm.InvoiceDetails!.CurrentCustomerCreditBalance);
        Assert.Equal(0, vm.InvoiceDetails.CreditApplied);
        Assert.Equal(0, vm.InvoiceDetails.CreditCreated);
        Assert.Equal(100, vm.InvoiceDetails.GrandTotal);
        Assert.Equal(100, vm.InvoiceDetails.AmountAfterCredit);
        Assert.Equal(100, Assert.Single(vm.InvoiceDetails.Payments).Amount);
    }

    [Fact]
    public async Task MoneyAppliedToOldDuesIsNotMisreportedAsAdvanceCreatedOrSpent()
    {
        using var fixture = new InvoiceFixture();
        await fixture.CreateSaleAsync(100, 0);
        var sourceId = await fixture.CreateSaleAsync(50, 200, keepExtra: true);
        var vm = fixture.ViewModel;
        await vm.OpenInvoiceCommand.ExecuteAsync(sourceId);
        Assert.Equal(50, vm.InvoiceDetails!.CreditCreated);
        Assert.Equal(-50, vm.InvoiceDetails.CreditBalance);
        Assert.Equal(0, vm.InvoiceDetails.CreditUsedElsewhere);
        Assert.Equal(100, Assert.Single(vm.InvoiceDetails.OtherInvoiceAdjustments).Amount);
        await fixture.CreateSaleAsync(30, 0);
        await vm.OpenInvoiceCommand.ExecuteAsync(sourceId);
        Assert.Equal(50, vm.InvoiceDetails!.CreditCreated);
        Assert.Equal(30, vm.InvoiceDetails.CreditUsedElsewhere);
        Assert.Equal(-20, vm.InvoiceDetails.CreditBalance);
        Assert.Equal(2, vm.InvoiceDetails.OtherInvoiceAdjustments.Count);
    }

    [Fact]
    public async Task InvoiceNeverShowsAnotherCustomersAvailableCredit()
    {
        using var fixture = new InvoiceFixture();
        var invoiceId = await fixture.AddInvoiceAsync("FIRST-CUSTOMER");
        using (var database = fixture.CreateDatabase())
        {
            var other = new Customer { Name = "Other customer", PhoneNumber = "8765432109" };
            database.Customers.Add(other);
            await database.SaveChangesAsync();
            using var transaction = await database.Database.BeginTransactionAsync();
            await CustomerAccountsService.PostAsync(database, other, null,
                new CustomerPaymentRequest(Guid.NewGuid(), 500, "Cash", true, true, true, 0, 0), DateTime.UtcNow);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await fixture.ViewModel.OpenInvoiceCommand.ExecuteAsync(invoiceId);
        Assert.False(fixture.ViewModel.InvoiceDetails!.HasCurrentCustomerCredit);
        Assert.Equal(0, fixture.ViewModel.InvoiceDetails.CurrentCustomerCredit);
    }

    private sealed class InvoiceFixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public SalesViewModel ViewModel { get; }
        public InvoiceFixture(bool canWrite = true)
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            database.Customers.Add(new Customer { Id = 1, Name = "Customer", PhoneNumber = "+919876543210" });
            database.SaveChanges();
            ViewModel = new SalesViewModel(CreateDatabase, () => canWrite, _ => Task.CompletedTask);
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<int> AddInvoiceAsync(string number, decimal total = 100, decimal paid = 0, bool includeItems = true)
        {
            using var database = CreateDatabase();
            var invoice = new SalesInvoice { InvoiceNumber = number, CustomerId = 1, CustomerName = "Customer",
                CustomerPhoneNumber = "9876543210", SellerStateCode = "", PlaceOfSupplyStateCode = "", TaxableAmount = total,
                GrandTotal = total, AmountPaid = paid, PaymentMode = "Cash", IssuedAtUtc = DateTime.UtcNow.AddDays(-7) };
            if (includeItems) invoice.Lines.Add(new SalesInvoiceLine { ItemName = number + " item", UnitCode = "each",
                Quantity = 1, UnitPrice = total, TaxableAmount = total, LineTotal = total });
            database.SalesInvoices.Add(invoice);
            database.CustomerCreditNotes.Add(new CustomerCreditNote { SalesInvoice = invoice, CustomerId = 1,
                CustomerName = invoice.CustomerName, PhoneNumber = "9876543210", AmountDue = total - paid, OriginalAmountDue = total - paid,
                NotificationStatus = "Not sent" });
            await database.SaveChangesAsync();
            return invoice.Id;
        }
        public async Task PostPaymentAsync(decimal amount, bool includeDues, DateTime at)
        {
            using var database = CreateDatabase();
            using var transaction = await database.Database.BeginTransactionAsync();
            var customer = await database.Customers.SingleAsync();
            var balance = (await CustomerAccountsService.LoadBalancesAsync(database)).GetValueOrDefault(1) ?? new CustomerAccountBalance(0, 0);
            await CustomerAccountsService.PostAsync(database, customer, null,
                new CustomerPaymentRequest(Guid.NewGuid(), amount, "Cash", includeDues, true, true, balance.Outstanding, balance.Advance), at);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        public async Task<int> CreateSaleAsync(decimal total, decimal received, bool keepExtra = false)
        {
            ViewModel.CloseInvoiceDetailsCommand.Execute(null);
            await ViewModel.LoadAsync();
            Assert.False(ViewModel.HasError, ViewModel.ErrorMessage);
            ViewModel.ShowInvoiceEditorCommand.Execute(null);
            ViewModel.CustomerPhoneNumber = "9876543210";
            ViewModel.ApplyGst = false;
            ViewModel.IncludePreviousDues = ViewModel.UseCustomerCredit = true;
            ViewModel.KeepExtraAsCredit = keepExtra;
            Assert.Empty(ViewModel.Lines);
            ViewModel.AddManualLineCommand.Execute(null);
            ViewModel.Lines[0].UnitPrice = total;
            ViewModel.AmountPaid = received;
            await ViewModel.SaveInvoiceCommand.ExecuteAsync(null);
            Assert.False(ViewModel.HasError, ViewModel.ErrorMessage);
            using var database = CreateDatabase();
            return await database.SalesInvoices.OrderByDescending(invoice => invoice.Id).Select(invoice => invoice.Id).FirstAsync();
        }
        public void Dispose() => connection.Dispose();
    }
}
