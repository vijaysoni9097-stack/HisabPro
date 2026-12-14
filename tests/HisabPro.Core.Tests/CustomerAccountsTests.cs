using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Business;
using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Messaging;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class CustomerAccountsTests
{
    [Fact]
    public async Task ReturningCustomerPaymentClearsOldestDuesThenNewInvoiceAndHistoryRetainsClearance()
    {
        using var fixture = new AccountFixture();
        var oldId = await fixture.AddInvoiceAsync("OLD-1", 100, 10);
        var vm = fixture.ViewModel;
        await fixture.PrepareSaleAsync(100);
        Assert.Equal(90, vm.PreviousDues);
        Assert.Equal(190, vm.TotalToCollect);
        vm.AmountPaid = 150;
        Assert.Equal(40, vm.BalanceDue);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using (var database = fixture.CreateDatabase())
        {
            var old = (await database.SalesInvoices.FindAsync(oldId))!;
            Assert.Equal(100, old.GrandTotal);
            Assert.Equal(100, old.AmountPaid);
            Assert.NotNull(old.SettledAtUtc);
            var newInvoice = await database.SalesInvoices.SingleAsync(invoice => invoice.Id != oldId);
            Assert.Equal(100, newInvoice.GrandTotal);
            Assert.Equal(60, newInvoice.AmountPaid);
            Assert.Null(newInvoice.SettledAtUtc);
            var notes = await database.CustomerCreditNotes.OrderBy(note => note.Id).ToListAsync();
            Assert.Equal(90, notes[0].OriginalAmountDue);
            Assert.Equal(0, notes[0].AmountDue);
            Assert.NotNull(notes[0].SettledAtUtc);
            Assert.Equal(40, notes[1].AmountDue);
            var receipt = await database.CustomerPayments.Include(payment => payment.AppliedAllocations).SingleAsync();
            Assert.Equal(150, receipt.AmountReceived);
            Assert.Equal(2, receipt.AppliedAllocations.Count);
            Assert.Equal(90, receipt.AppliedAllocations.Single(item => item.SalesInvoiceId == oldId).Amount);
        }
        vm.CustomerPhoneNumber = "9876543210";
        Assert.Equal(40, vm.PreviousDues);
        var cleared = vm.RecentCreditNotes.Single(note => note.InvoiceNumber == "OLD-1");
        Assert.Equal("Cleared", cleared.PaymentStatus);
        Assert.False(cleared.CanRetryNotification);
        Assert.StartsWith("Cleared ", cleared.ClearedLabel);
        var notifications = fixture.Notifications.Count;
        await ((IAsyncRelayCommand)cleared.RetryCommand).ExecuteAsync(null);
        Assert.Equal(notifications, fixture.Notifications.Count);
        vm.AccountAmountReceived = 40;
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(0, vm.PreviousDues);
        Assert.All(vm.RecentInvoices, invoice => Assert.Equal("Paid", invoice.PaymentStatus));
        Assert.All(vm.RecentCreditNotes, note => Assert.Equal("Cleared", note.PaymentStatus));
        Assert.Equal(2, vm.CustomerPaymentHistory.Count);
        Assert.Contains(vm.CustomerPaymentHistory, row => row.AllocationDetails.Contains("OLD-1"));
        vm.ShowCustomerHistoryCommand.Execute(null);
        Assert.True(vm.IsInvoiceHistory);
        Assert.Equal(2, vm.RecentInvoices.Count);
    }

    [Fact]
    public async Task StandalonePartialPaymentKeepsOriginalDueAndClearsOnTheFinalPayment()
    {
        using var fixture = new AccountFixture();
        var id = await fixture.AddInvoiceAsync("PARTIAL", 150);
        await fixture.SelectCustomerAsync();
        var vm = fixture.ViewModel;
        vm.AccountAmountReceived = 40;
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(110, vm.PreviousDues);
        var row = Assert.Single(vm.RecentCreditNotes);
        Assert.Equal(150, row.OriginalAmountDue);
        Assert.Equal("Partially cleared", row.PaymentStatus);
        Assert.Null(row.SettledAtUtc);
        vm.AccountAmountReceived = 110;
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(0, vm.PreviousDues);
        Assert.Equal("Cleared", Assert.Single(vm.RecentCreditNotes).PaymentStatus);
        using var database = fixture.CreateDatabase();
        Assert.Equal(150, (await database.SalesInvoices.FindAsync(id))!.AmountPaid);
        Assert.Single(await database.SalesInvoices.ToListAsync());
        Assert.Empty(await database.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task RecordedPaymentNotifiesConsentedCustomerAndBusinessForAffectedInvoice()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("PAYMENT-1", 100, 20);
        using (var database = fixture.CreateDatabase())
        {
            (await database.Customers.SingleAsync()).HasWhatsAppConsent = true;
            (await database.BusinessConfigurations.SingleAsync()).PhoneNumber = "+919123456789";
            await database.SaveChangesAsync();
        }

        await fixture.SelectCustomerAsync();
        fixture.ViewModel.AccountAmountReceived = 30;
        await fixture.ViewModel.RecordCustomerPaymentCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        Assert.Empty(fixture.WhatsAppInvoices);
        Assert.Equal(2, fixture.WhatsAppMessages.Count);
        Assert.Contains(fixture.WhatsAppMessages, message => message.RecipientPhoneNumber == "+919876543210");
        Assert.Contains(fixture.WhatsAppMessages, message => message.RecipientPhoneNumber == "+919123456789");
        Assert.All(fixture.WhatsAppMessages, message =>
        {
            Assert.Equal("PAYMENT-1", message.InvoiceNumber);
            Assert.Equal(50, message.AmountPaid);
            Assert.Equal(50, message.AmountDue);
        });
    }

    [Fact]
    public async Task FullyPaidInvoiceNotifiesConsentedCustomerAndBusiness()
    {
        using var fixture = new AccountFixture();
        using (var database = fixture.CreateDatabase())
        {
            (await database.Customers.SingleAsync()).HasWhatsAppConsent = true;
            (await database.BusinessConfigurations.SingleAsync()).PhoneNumber = "+919123456789";
            await database.SaveChangesAsync();
        }

        await fixture.PrepareSaleAsync(75);
        fixture.ViewModel.AmountPaid = 75;
        await fixture.ViewModel.SaveInvoiceCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        Assert.Single(fixture.WhatsAppInvoices);
        Assert.Equal("+919876543210", Assert.Single(fixture.WhatsAppInvoices).RecipientPhoneNumber);
        Assert.Single(fixture.WhatsAppMessages);
        Assert.Equal("+919123456789", Assert.Single(fixture.WhatsAppMessages).RecipientPhoneNumber);
        Assert.All(fixture.WhatsAppMessages, message =>
        {
            Assert.Equal(75, message.InvoiceTotal);
            Assert.Equal(75, message.AmountPaid);
            Assert.Equal(0, message.AmountDue);
        });
    }

    [Fact]
    public async Task UnpaidInvoiceSendsPdfToOptedInCustomerAndLeavesCreditRetryAvailable()
    {
        using var fixture = new AccountFixture();
        using (var database = fixture.CreateDatabase())
        {
            (await database.BusinessConfigurations.SingleAsync()).PhoneNumber = "+919123456789";
            await database.SaveChangesAsync();
        }

        await fixture.PrepareSaleAsync(75);
        fixture.ViewModel.AmountPaid = 25;
        await fixture.ViewModel.SaveInvoiceCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        var businessMessage = Assert.Single(fixture.WhatsAppMessages);
        Assert.Equal("+919123456789", businessMessage.RecipientPhoneNumber);
        Assert.Equal(75, businessMessage.InvoiceTotal);
        Assert.Equal(25, businessMessage.AmountPaid);
        Assert.Equal(50, businessMessage.AmountDue);

        Assert.Empty(fixture.Notifications);
        using var savedDatabase = fixture.CreateDatabase();
        var creditNoteId = (await savedDatabase.CustomerCreditNotes.SingleAsync()).Id;
        await fixture.ViewModel.RetryCreditNotificationCommand.ExecuteAsync(creditNoteId);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        Assert.Single(fixture.Notifications);
        Assert.Single(fixture.WhatsAppMessages);
    }

    [Fact]
    public async Task AdvanceIsAppliedToLaterInvoiceOnceAndRemainingCreditIsAvailableOnNextVisit()
    {
        using var fixture = new AccountFixture();
        await fixture.SelectCustomerAsync();
        var vm = fixture.ViewModel;
        vm.AccountAmountReceived = 200;
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(200, vm.AvailableCustomerCredit);
        using (var database = fixture.CreateDatabase()) Assert.Empty(await database.SalesInvoices.ToListAsync());
        await fixture.PrepareSaleAsync(120);
        Assert.Equal(120, vm.CustomerCreditApplied);
        Assert.Equal(0, vm.TotalToCollect);
        Assert.Equal(80, vm.CreditAfterPayment);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await fixture.SelectCustomerAsync();
        Assert.Equal(80, vm.AvailableCustomerCredit);
        Assert.Equal(0, vm.PreviousDues);
        await fixture.PrepareSaleAsync(100);
        Assert.Equal(80, vm.CustomerCreditApplied);
        Assert.Equal(20, vm.TotalToCollect);
        vm.AmountPaid = 20;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await fixture.SelectCustomerAsync();
        Assert.Equal(0, vm.AvailableCustomerCredit);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(220, (await saved.CustomerPayments.ToListAsync()).Sum(payment => payment.AmountReceived));
        Assert.Equal(220, (await saved.CustomerPaymentAllocations.ToListAsync()).Sum(item => item.Amount));
        Assert.All(await saved.SalesInvoices.ToListAsync(), invoice => Assert.Equal(invoice.GrandTotal, invoice.AmountPaid));
        Assert.Empty(await saved.CustomerCreditNotes.ToListAsync());
        Assert.Contains(vm.CustomerPaymentHistory, row => row.AdvanceUsed == 120 && row.AmountReceived == 0);
    }

    [Fact]
    public async Task BothPriorDuesAndAdvanceAreCarriedIntoTheNextSaleWithoutInflatingSales()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("OLD", 100);
        await fixture.PrepareSaleAsync(100);
        var vm = fixture.ViewModel;
        vm.IncludePreviousDues = false;
        vm.UseCustomerCredit = false;
        vm.KeepExtraAsCredit = true;
        vm.AmountPaid = 150;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await fixture.PrepareSaleAsync(100);
        vm.IncludePreviousDues = vm.UseCustomerCredit = true;
        Assert.Equal(100, vm.PreviousDues);
        Assert.Equal(50, vm.AvailableCustomerCredit);
        Assert.Equal(50, vm.CustomerCreditApplied);
        Assert.Equal(150, vm.TotalToCollect);
        vm.AmountPaid = 150;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await fixture.SelectCustomerAsync();
        Assert.Equal(0, vm.PreviousDues);
        Assert.Equal(0, vm.AvailableCustomerCredit);
        var reports = new AccountsReportsViewModel(fixture.CreateDatabase);
        await reports.LoadAsync();
        Assert.False(reports.HasError, reports.ErrorMessage);
        Assert.Equal(300, reports.SalesTotal);
        Assert.Equal(300, reports.SalesCollected);
        Assert.Equal(0, reports.CustomerReceivables);
        Assert.Equal(0, reports.CustomerAdvanceAvailable);
    }

    [Theory]
    [InlineData("Cash")]
    [InlineData("UPI")]
    public async Task ExtraCanBeExplicitlyKeptAsAdvanceForANewCustomer(string mode)
    {
        using var fixture = new AccountFixture();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "8765432109";
        vm.CustomerName = "New customer";
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[0].UnitPrice = 100;
        vm.SelectedPaymentMode = mode;
        vm.KeepExtraAsCredit = true;
        vm.AmountPaid = 150;
        Assert.Equal(50, vm.AdvanceAdded);
        Assert.Equal(0, vm.ChangeDue);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        vm.CustomerPhoneNumber = "8765432109";
        Assert.Equal(50, vm.AvailableCustomerCredit);
        using var saved = fixture.CreateDatabase();
        var receipt = await saved.CustomerPayments.SingleAsync();
        Assert.Equal(150, receipt.AmountReceived);
        Assert.Equal(0, receipt.ChangeGiven);
        Assert.Equal(100, (await saved.SalesInvoices.SingleAsync()).AmountPaid);
    }

    [Fact]
    public async Task CreditCanBeLeftUnusedAndCashExtraRemainsChangeByDefault()
    {
        using var fixture = new AccountFixture();
        await fixture.PostPaymentAsync(200);
        await fixture.PrepareSaleAsync(100);
        var vm = fixture.ViewModel;
        vm.UseCustomerCredit = false;
        vm.AmountPaid = 150;
        Assert.Equal(100, vm.TotalToCollect);
        Assert.Equal(50, vm.ChangeDue);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await fixture.SelectCustomerAsync();
        Assert.Equal(200, vm.AvailableCustomerCredit);
        using var saved = fixture.CreateDatabase();
        var payment = await saved.CustomerPayments.OrderByDescending(item => item.Id).FirstAsync();
        Assert.Equal(100, payment.AmountReceived);
        Assert.Equal(50, payment.ChangeGiven);
    }

    [Fact]
    public async Task CustomerFundsAndDuesAreNeverSharedBetweenDifferentCustomerIds()
    {
        using var fixture = new AccountFixture();
        await fixture.PostPaymentAsync(100);
        using (var database = fixture.CreateDatabase())
        {
            database.Customers.Add(new Customer { Name = "Other customer", PhoneNumber = "8765432109" });
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.CustomerPhoneNumber = "8765432109";
        Assert.Equal(0, vm.AvailableCustomerCredit);
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[0].UnitPrice = 50;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        vm.CustomerPhoneNumber = "9876543210";
        Assert.Equal(100, vm.AvailableCustomerCredit);
        Assert.Equal(0, vm.PreviousDues);
    }

    [Fact]
    public async Task StaleBalanceRejectsPostingUntilRefreshedWithoutChangingTheInvoiceDraft()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("OLD", 100);
        await fixture.PrepareSaleAsync(50);
        var vm = fixture.ViewModel;
        vm.AmountPaid = 100;
        await fixture.PostPaymentAsync(40);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.Contains("balance changed", vm.ErrorMessage);
        Assert.Single(vm.Lines);
        using (var database = fixture.CreateDatabase())
        {
            Assert.Single(await database.SalesInvoices.ToListAsync());
            Assert.Single(await database.CustomerPayments.ToListAsync());
        }
        await vm.CheckCustomerPhoneCommand.ExecuteAsync(null);
        Assert.Equal(60, vm.PreviousDues);
        Assert.Equal(110, vm.TotalToCollect);
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(2, await saved.SalesInvoices.CountAsync());
        Assert.Equal(10, (await saved.CustomerCreditNotes.OrderByDescending(item => item.Id).FirstAsync()).AmountDue);
    }

    [Fact]
    public async Task PaymentRetryIsIdempotentAndChangedPayloadCannotReuseItsOperationId()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("OLD", 100);
        var operation = Guid.NewGuid();
        await fixture.PostPaymentAsync(40, operationId: operation);
        await fixture.PostPaymentAsync(40, operationId: operation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PostPaymentAsync(50, operationId: operation));
        using var saved = fixture.CreateDatabase();
        Assert.Single(await saved.CustomerPayments.ToListAsync());
        Assert.Single(await saved.CustomerPaymentAllocations.ToListAsync());
        Assert.Equal(40, (await saved.SalesInvoices.SingleAsync()).AmountPaid);
    }

    [Fact]
    public async Task StorageFailureRollsBackInvoicePaymentAndOldDebtAdjustmentsTogether()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("OLD", 100);
        using (var database = fixture.CreateDatabase())
            await database.Database.ExecuteSqlRawAsync("CREATE TRIGGER RejectReceipt BEFORE INSERT ON CustomerPayments BEGIN SELECT RAISE(ABORT, 'Storage failure'); END;");
        await fixture.PrepareSaleAsync(100);
        var vm = fixture.ViewModel;
        vm.AmountPaid = 200;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.False(vm.IsBusy);
        Assert.Single(vm.Lines);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(0, (await saved.SalesInvoices.SingleAsync()).AmountPaid);
        Assert.Equal(100, (await saved.CustomerCreditNotes.SingleAsync()).AmountDue);
        Assert.Null((await saved.CustomerCreditNotes.SingleAsync()).SettledAtUtc);
        Assert.Empty(await saved.CustomerPayments.ToListAsync());
        Assert.Empty(await saved.CustomerPaymentAllocations.ToListAsync());
    }

    [Fact]
    public async Task LaterCollectionsAreCountedOnReceiptDateAndAdvanceConsumptionIsNotCashAgain()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("LAST-YEAR", 100, 20, DateTime.UtcNow.AddYears(-1));
        await fixture.PostPaymentAsync(50);
        var reports = new AccountsReportsViewModel(fixture.CreateDatabase);
        await reports.LoadAsync();
        Assert.False(reports.HasError, reports.ErrorMessage);
        Assert.Equal(0, reports.SalesTotal);
        Assert.Equal(50, reports.SalesCollected);
        Assert.Equal(50, reports.RecordedCashMovement);
        reports.SelectedPeriod = "All time";
        await reports.LoadAsync();
        Assert.Equal(70, reports.SalesCollected);
        Assert.Equal(30, reports.CustomerReceivables);
        await fixture.PostPaymentAsync(130); // Clear 30, leave 100 advance.
        await fixture.PrepareSaleAsync(100);
        await fixture.ViewModel.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        await reports.LoadAsync();
        Assert.Equal(200, reports.SalesCollected);
        Assert.Equal(0, reports.CustomerAdvanceAvailable);
        Assert.Equal(0, reports.CustomerReceivables);
        reports.SelectedPeriod = "This financial year";
        await reports.LoadAsync();
        Assert.Equal(180, reports.SalesCollected);
        var overview = new OverviewViewModel(_ => Task.CompletedTask, fixture.CreateDatabase);
        await overview.LoadAsync();
        Assert.Contains(overview.RecentActivity, row => row.DocumentType == "Customer payment");
    }

    [Fact]
    public async Task AdvanceReceivedLastYearCanPayThisYearsBillWithoutNewCashCollection()
    {
        using var fixture = new AccountFixture();
        await fixture.PostPaymentAsync(150, at: DateTime.UtcNow.AddYears(-1));
        await fixture.PrepareSaleAsync(100);
        await fixture.ViewModel.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        var reports = new AccountsReportsViewModel(fixture.CreateDatabase);
        await reports.LoadAsync();
        Assert.False(reports.HasError, reports.ErrorMessage);
        Assert.Equal(100, reports.SalesTotal);
        Assert.Equal(0, reports.SalesCollected);
        Assert.Equal(0, reports.CustomerReceivables);
        Assert.Equal(50, reports.CustomerAdvanceAvailable);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.001")]
    public async Task InvalidReceiptAmountsAndReadOnlyModeDoNotChangeBalances(string amount)
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("OLD", 100);
        await fixture.SelectCustomerAsync();
        var vm = fixture.ViewModel;
        vm.AccountAmountReceived = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        var readOnly = new SalesViewModel(fixture.CreateDatabase, () => false, _ => Task.CompletedTask);
        await readOnly.LoadAsync();
        readOnly.CustomerPhoneNumber = "9876543210";
        readOnly.AccountAmountReceived = 100;
        await readOnly.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.True(readOnly.HasError);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.CustomerPayments.ToListAsync());
        Assert.Equal(0, (await saved.SalesInvoices.SingleAsync()).AmountPaid);
    }

    [Fact]
    public async Task MigrationRetainsLegacyPaymentsAndAddsOriginalDueAndClearanceWithoutInventingAdvance()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
        using (var old = new HisabProDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261106073731_InlineSalesCustomers");
            old.Customers.Add(new Customer { Name = "Customer", PhoneNumber = "9876543210" });
            await old.SaveChangesAsync();
            await old.Database.ExecuteSqlRawAsync("""
                INSERT INTO SalesInvoices (Id, InvoiceNumber, IssuedAtUtc, CustomerName, CustomerId, SellerStateCode, PlaceOfSupplyStateCode, PricesIncludeGst, TaxableAmount, DiscountAmount, CgstAmount, SgstAmount, IgstAmount, GrandTotal, AmountPaid, PaymentMode)
                VALUES (1, 'UNPAID', '2026-01-01', 'Customer', 1, '27', '27', 0, '100', '0', '0', '0', '0', '100', '20', 'Cash'),
                       (2, 'PAID', '2026-01-01', 'Customer', 1, '27', '27', 0, '100', '0', '0', '0', '0', '100', '100', 'Cash');
                INSERT INTO CustomerCreditNotes (SalesInvoiceId, CustomerId, CustomerName, PhoneNumber, AmountDue, CreatedAtUtc, NotificationStatus)
                VALUES (1, 1, 'Customer', '9876543210', '80', '2026-01-01', 'Not sent'),
                       (2, 1, 'Customer', '9876543210', '100', '2026-01-01', 'Not sent');
                """);
        }
        using var database = new HisabProDbContext(options);
        await database.Database.MigrateAsync();
        var notes = await database.CustomerCreditNotes.OrderBy(note => note.Id).ToListAsync();
        Assert.Equal(80, notes[0].OriginalAmountDue);
        Assert.Equal(80, notes[0].AmountDue);
        Assert.Null(notes[0].SettledAtUtc);
        Assert.Equal(100, notes[1].OriginalAmountDue);
        Assert.Equal(0, notes[1].AmountDue);
        Assert.NotNull(notes[1].SettledAtUtc);
        Assert.Empty(await database.CustomerPayments.ToListAsync());
        var balance = (await CustomerAccountsService.LoadBalancesAsync(database))[1];
        Assert.Equal(80, balance.Outstanding);
        Assert.Equal(0, balance.Advance);
        Assert.False(database.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task ExistingAdvanceCanClearOldDuesWithoutReceivingMoreMoneyOrCreatingAnInvoice()
    {
        using var fixture = new AccountFixture();
        await fixture.AddInvoiceAsync("OLD", 100);
        await fixture.PrepareSaleAsync(50);
        var vm = fixture.ViewModel;
        vm.IncludePreviousDues = false;
        vm.KeepExtraAsCredit = true;
        vm.AmountPaid = 100;
        await vm.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        await fixture.SelectCustomerAsync();
        Assert.Equal(100, vm.PreviousDues);
        Assert.Equal(50, vm.AvailableCustomerCredit);
        vm.AccountAmountReceived = 0;
        await vm.RecordCustomerPaymentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(50, vm.PreviousDues);
        Assert.Equal(0, vm.AvailableCustomerCredit);
        var adjustment = vm.CustomerPaymentHistory.First();
        Assert.Equal(0, adjustment.AmountReceived);
        Assert.Equal(50, adjustment.AdvanceUsed);
        using var database = fixture.CreateDatabase();
        Assert.Equal(2, await database.SalesInvoices.CountAsync());
        Assert.Equal(100, (await database.CustomerPayments.ToListAsync()).Sum(payment => payment.AmountReceived));
    }

    [Fact]
    public async Task DatabaseBackupRetainsReceiptsAllocationsAndAvailableCredit()
    {
        using var fixture = new AccountFixture();
        await fixture.PostPaymentAsync(200);
        await fixture.PrepareSaleAsync(75);
        await fixture.ViewModel.SaveInvoiceCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        var folder = Path.Combine(Path.GetTempPath(), "hisabpro-payment-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var sourcePath = Path.Combine(folder, "source.db");
            using (var database = fixture.CreateDatabase())
            using (var source = new SqliteConnection($"Data Source={sourcePath};Pooling=False"))
            {
                source.Open();
                ((SqliteConnection)database.Database.GetDbConnection()).BackupDatabase(source);
            }
            var backupPath = await BackupAndCsvMigration.CreateBackupFromDatabaseAsync(sourcePath, Path.Combine(folder, "backups"), 2);
            var backupOptions = new DbContextOptionsBuilder<HisabProDbContext>()
                .UseSqlite($"Data Source={backupPath};Pooling=False").Options;
            using var restored = new HisabProDbContext(backupOptions);
            Assert.Equal(2, await restored.CustomerPayments.CountAsync());
            Assert.Single(await restored.CustomerPaymentAllocations.ToListAsync());
            var balances = await CustomerAccountsService.LoadBalancesAsync(restored);
            Assert.Equal(125, balances[1].Advance);
            Assert.Equal(0, balances[1].Outstanding);
            Assert.NotNull((await restored.SalesInvoices.SingleAsync()).SettledAtUtc);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private sealed class AccountFixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public SalesViewModel ViewModel { get; }
        public List<int> Notifications { get; } = [];
        public List<WhatsAppCreditMessage> WhatsAppMessages { get; } = [];
        public List<WhatsAppInvoice> WhatsAppInvoices { get; } = [];
        public AccountFixture()
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            database.Customers.Add(new Customer { Id = 1, Name = "Customer", PhoneNumber = "+919876543210" });
            database.BusinessConfigurations.Add(new BusinessConfiguration { Id = 1, BusinessName = "Business" });
            database.SaveChanges();
            ViewModel = new SalesViewModel(
                CreateDatabase,
                () => true,
                id => { Notifications.Add(id); return Task.CompletedTask; },
                message =>
                {
                    WhatsAppMessages.Add(message);
                    return Task.FromResult(new WhatsAppSendResult("wamid.test"));
                },
                invoice =>
                {
                    WhatsAppInvoices.Add(invoice);
                    return Task.FromResult(new WhatsAppSendResult("wamid.invoice"));
                });
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<int> AddInvoiceAsync(string number, decimal total, decimal paid = 0, DateTime? issuedAt = null)
        {
            using var database = CreateDatabase();
            var invoice = new SalesInvoice { InvoiceNumber = number, CustomerId = 1, CustomerName = "Customer",
                CustomerPhoneNumber = "9876543210", SellerStateCode = "", PlaceOfSupplyStateCode = "", GrandTotal = total,
                AmountPaid = paid, PaymentMode = "Cash", IssuedAtUtc = issuedAt ?? DateTime.UtcNow.AddDays(-2) };
            database.SalesInvoices.Add(invoice);
            if (paid < total) database.CustomerCreditNotes.Add(new CustomerCreditNote { SalesInvoice = invoice, CustomerId = 1,
                CustomerName = "Customer", PhoneNumber = "9876543210", OriginalAmountDue = total - paid,
                AmountDue = total - paid, NotificationStatus = "Not sent" });
            await database.SaveChangesAsync();
            return invoice.Id;
        }
        public async Task SelectCustomerAsync()
        {
            await ViewModel.LoadAsync();
            Assert.False(ViewModel.HasError, ViewModel.ErrorMessage);
            ViewModel.CustomerPhoneNumber = "9876543210";
            ViewModel.ApplyGst = false;
        }
        public async Task PrepareSaleAsync(decimal total)
        {
            await SelectCustomerAsync();
            ViewModel.AddManualLineCommand.Execute(null);
            ViewModel.Lines.Last().UnitPrice = total;
        }
        public async Task PostPaymentAsync(decimal amount, Guid? operationId = null, DateTime? at = null)
        {
            using var database = CreateDatabase();
            using var transaction = await database.Database.BeginTransactionAsync();
            var customer = await database.Customers.SingleAsync(item => item.Id == 1);
            var balances = await CustomerAccountsService.LoadBalancesAsync(database);
            var balance = balances.GetValueOrDefault(1) ?? new CustomerAccountBalance(0, 0);
            await CustomerAccountsService.PostAsync(database, customer, null,
                new CustomerPaymentRequest(operationId ?? Guid.NewGuid(), amount, "Cash", true, true, true, balance.Outstanding, balance.Advance),
                at ?? DateTime.UtcNow);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        public void Dispose() => connection.Dispose();
    }
}
