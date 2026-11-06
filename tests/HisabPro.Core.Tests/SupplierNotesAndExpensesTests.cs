using HisabPro.Core.Accounting;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Accounting;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class SupplierNotesAndExpensesTests
{
    [Fact]
    public async Task ReturnAndSupplierCreditReduceStockAndBalanceExactlyOnce()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var request = fixture.ReturnRequest(purchase, 2);
        var returned = await fixture.Notes.PostReturnAsync(request);
        var repeated = await fixture.Notes.PostReturnAsync(request);
        Assert.Equal(returned.Id, repeated.Id);
        Assert.Equal(236m, returned.TotalAmount);
        Assert.Equal(-236m, returned.PayableChange);
        Assert.Equal(0, returned.TaxSign);
        var credit = await fixture.Notes.PostAdjustmentAsync(fixture.CreditRequest(purchase.Id, returned.Id));
        Assert.Equal(236m, credit.TotalAmount);
        Assert.Equal(0m, credit.PayableChange);
        Assert.Equal(-1, credit.TaxSign);
        using var database = fixture.CreateDatabase();
        Assert.Equal(2, await database.SupplierNotes.CountAsync());
        Assert.Equal(2, await database.StockMovements.CountAsync());
        Assert.Equal(8m, StockBalance.Calculate(await database.StockMovements.ToListAsync()));
        var balances = SupplierBalances.Calculate(await database.PurchaseInvoices.ToListAsync(), await database.SupplierNotes.ToListAsync());
        Assert.Equal(964m, Assert.Single(balances).Balance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostAdjustmentAsync(
            fixture.CreditRequest(purchase.Id, returned.Id) with { SupplierDocumentNumber = "ANOTHER-CN" }));
    }

    [Fact]
    public async Task RejectsReturnAboveRemainingInvoiceQuantityWithoutPartialWrites()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        await fixture.Notes.PostReturnAsync(fixture.ReturnRequest(purchase, 6));
        // More stock from another purchase must not increase this invoice's return allowance.
        using (var database = fixture.CreateDatabase())
        {
            database.StockMovements.Add(new StockMovement { ProductId = purchase.Lines.First().ProductId!.Value,
                Type = StockMovementType.Purchase, QuantityInBaseUnit = 20, BaseUnitCode = "each", Reference = "OTHER-PURCHASE" });
            await database.SaveChangesAsync();
        }
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostReturnAsync(fixture.ReturnRequest(purchase, 5)));
        Assert.Contains("remain returnable", exception.Message);
        using var saved = fixture.CreateDatabase();
        Assert.Single(await saved.SupplierNotes.ToListAsync());
        Assert.Equal(3, await saved.StockMovements.CountAsync());
    }

    [Fact]
    public async Task ChecksAggregatedStockWhenProductOccursOnMultiplePurchaseLines()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        using (var database = fixture.CreateDatabase())
        {
            var line = purchase.Lines.First();
            database.PurchaseInvoiceLines.Add(new PurchaseInvoiceLine
            {
                PurchaseInvoiceId = purchase.Id, ProductId = line.ProductId, ItemName = "Item", UnitCode = "each",
                Quantity = 5, UnitPrice = 100, TaxableAmount = 500, LineTotal = 500
            });
            database.StockMovements.Add(new StockMovement { ProductId = line.ProductId!.Value,
                Type = StockMovementType.Sale, QuantityInBaseUnit = 6, BaseUnitCode = "each", Reference = "SALE" });
            await database.SaveChangesAsync();
            purchase = await database.PurchaseInvoices.Include(invoice => invoice.Lines).SingleAsync();
        }
        var request = new SupplierReturnRequest(Guid.NewGuid(), purchase.Id, FinanceFixture.Today, "Returning items",
            purchase.Lines.Select(line => new ReturnLineRequest(line.Id, 3)).ToList());
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostReturnAsync(request));
        Assert.Contains("current stock", exception.Message);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.SupplierNotes.ToListAsync());
        Assert.Empty(await saved.SupplierNoteLines.ToListAsync());
        Assert.Equal(2, await saved.StockMovements.CountAsync());
    }

    [Fact]
    public async Task PartialReturnRoundingReconcilesToTheOriginalAmountsOnFinalReturn()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        using (var database = fixture.CreateDatabase())
        {
            var line = await database.PurchaseInvoiceLines.SingleAsync();
            line.Quantity = 3; line.TaxableAmount = 1; line.CgstAmount = .01m; line.SgstAmount = .01m;
            line.LineTotal = 1.02m;
            await database.SaveChangesAsync();
        }
        for (var n = 0; n < 3; n++) await fixture.Notes.PostReturnAsync(fixture.ReturnRequest(purchase, 1));
        using var saved = fixture.CreateDatabase();
        var lines = await saved.SupplierNoteLines.ToListAsync();
        Assert.Equal(1.02m, lines.Sum(line => line.TotalAmount));
        Assert.Equal(1m, lines.Sum(line => line.TaxableAmount));
        Assert.Equal(.01m, lines.Sum(line => line.CgstAmount));
        Assert.Equal(.01m, lines.Sum(line => line.SgstAmount));
        Assert.All(lines, line => Assert.Equal(line.TotalAmount, line.TaxableAmount + line.CgstAmount + line.SgstAmount + line.IgstAmount));
    }

    [Fact]
    public async Task SupplierDebitAndStandaloneCreditAffectBalancesWithoutStockMovements()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var debit = await fixture.Notes.PostAdjustmentAsync(new(Guid.NewGuid(), purchase.Id, SupplierNoteKind.SupplierDebit,
            FinanceFixture.Today, "DN-1", "Additional charges", 100, 9, 9, 0));
        var credit = await fixture.Notes.PostAdjustmentAsync(new(Guid.NewGuid(), purchase.Id, SupplierNoteKind.SupplierCredit,
            FinanceFixture.Today, "CN-1", "Price reduction", 50, 4.5m, 4.5m, 0));
        Assert.Equal(118m, debit.PayableChange);
        Assert.Equal(-59m, credit.PayableChange);
        using var saved = fixture.CreateDatabase();
        Assert.Single(await saved.StockMovements.ToListAsync());
        Assert.Empty(await saved.SupplierNoteLines.ToListAsync());
        Assert.Equal(1259m, Assert.Single(SupplierBalances.Calculate(await saved.PurchaseInvoices.ToListAsync(), await saved.SupplierNotes.ToListAsync())).Balance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostAdjustmentAsync(new(Guid.NewGuid(), purchase.Id,
            SupplierNoteKind.SupplierCredit, FinanceFixture.Today, "CN-TOO-MUCH", "Too much credit", 2000, 0, 0, 0)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostAdjustmentAsync(new(Guid.NewGuid(), purchase.Id,
            SupplierNoteKind.SupplierDebit, FinanceFixture.Today, "DN-WRONG-TAX", "Wrong split", 100, 0, 0, 18)));
    }

    [Fact]
    public async Task SupplierCreditCannotReverseMoreTaxThanWasCharged()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var invalid = new SupplierAdjustmentRequest(Guid.NewGuid(), purchase.Id, SupplierNoteKind.SupplierCredit,
            FinanceFixture.Today, "CN-TAX", "Tax adjustment", 0, 100, 100, 0);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostAdjustmentAsync(invalid));
        Assert.Contains("credit tax exceeds", exception.Message);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.SupplierNotes.ToListAsync());
    }

    [Fact]
    public void BalancesKeepSupplierCreditSeparateFromOtherSuppliersPayables()
    {
        var purchases = new[]
        {
            new PurchaseInvoice { Id = 1, PurchaseNumber = "P1", SupplierName = "First", GrandTotal = 100,
                AmountPaid = 100, SellerStateCode = "27", SupplierStateCode = "27", PaymentMode = "Cash" },
            new PurchaseInvoice { Id = 2, PurchaseNumber = "P2", SupplierName = "Second", GrandTotal = 200,
                SellerStateCode = "27", SupplierStateCode = "27", PaymentMode = "Credit" }
        };
        var notes = new[] { new SupplierNote { PurchaseInvoiceId = 1, Kind = SupplierNoteKind.PurchaseReturnDebit,
            TotalAmount = 50, NoteNumber = "DN1", Reason = "Return" } };
        var balances = SupplierBalances.Calculate(purchases, notes);
        Assert.Equal(200m, balances.Sum(balance => Math.Max(0, balance.Balance)));
        Assert.Equal(50m, balances.Sum(balance => Math.Max(0, -balance.Balance)));
    }

    [Fact]
    public async Task DuplicateSupplierDocumentReferenceIsRejectedIgnoringCase()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var request = new SupplierAdjustmentRequest(Guid.NewGuid(), purchase.Id, SupplierNoteKind.SupplierCredit,
            FinanceFixture.Today, "CN-REF", "Discount", 10, 0, 0, 0);
        var first = await fixture.Notes.PostAdjustmentAsync(request);
        var retry = await fixture.Notes.PostAdjustmentAsync(request);
        Assert.Equal(first.Id, retry.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostAdjustmentAsync(request with
            { OperationId = Guid.NewGuid(), SupplierDocumentNumber = "cn-ref" }));
    }

    [Fact]
    public async Task InvalidDatesAndForeignPurchaseLinesDoNotCreateDocuments()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var request = fixture.ReturnRequest(purchase, 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostReturnAsync(request with { DocumentDateUtc = FinanceFixture.Today.AddDays(1) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostReturnAsync(request with { DocumentDateUtc = purchase.PurchasedAtUtc.AddDays(-1) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostReturnAsync(request with { Lines = [new(int.MaxValue, 1)] }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Notes.PostReturnAsync(request with { Lines = [new(purchase.Lines.First().Id, -1)] }));
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.SupplierNotes.ToListAsync());
    }

    [Theory]
    [InlineData("Freight / transport")]
    [InlineData("Employee salaries")]
    [InlineData("Gifts")]
    [InlineData("Other")]
    public async Task ExpenseCategoriesPersistAndRepeatedSubmissionDoesNotDuplicatePayment(string category)
    {
        using var fixture = new FinanceFixture();
        var request = fixture.ExpenseRequest(category, 150);
        var expense = await fixture.Expenses.RecordAsync(request);
        var retried = await fixture.Expenses.RecordAsync(request);
        Assert.Equal(expense.Id, retried.Id);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(category, (await saved.BusinessExpenses.SingleAsync()).Category);
        Assert.Empty(await saved.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task VoidingAnExpenseRetainsTheAuditRecordAndRemovesItFromTotals()
    {
        using var fixture = new FinanceFixture();
        var expense = await fixture.Expenses.RecordAsync(fixture.ExpenseRequest("Gifts", 250));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Expenses.VoidAsync(expense.Id, ""));
        await fixture.Expenses.VoidAsync(expense.Id, "Duplicate receipt");
        using var saved = fixture.CreateDatabase();
        var record = await saved.BusinessExpenses.SingleAsync();
        Assert.True(record.IsVoided);
        Assert.Equal("Duplicate receipt", record.VoidReason);
        Assert.NotNull(record.VoidedAtUtc);
        var vm = new ExpensesViewModel(fixture.CreateDatabase, () => true);
        await vm.LoadAsync();
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(0m, vm.MonthTotal);
        Assert.Empty(vm.ExpenseRows);
        vm.SelectedStatus = "Voided";
        Assert.False(Assert.Single(vm.ExpenseRows).CanVoid);
    }

    [Fact]
    public async Task RejectsIncompleteAndInvalidExpensePayments()
    {
        using var fixture = new FinanceFixture();
        var request = fixture.ExpenseRequest("Freight / transport", 100);
        foreach (var invalid in new[]
        {
            request with { Amount = 0 }, request with { Amount = -1 }, request with { Amount = 1.001m },
            request with { Category = "Unknown" }, request with { PaymentMode = "Credit" },
            request with { Payee = " " }, request with { Description = "" }, request with { PaidAtUtc = FinanceFixture.Today.AddDays(1) }
        }) await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Expenses.RecordAsync(invalid));
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.BusinessExpenses.ToListAsync());
    }

    [Fact]
    public async Task ReportsIncludeReturnsNotesExpensesAndSupplierCreditsWithoutTreatingNotesAsCash()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync(paid: 1200);
        var returned = await fixture.Notes.PostReturnAsync(fixture.ReturnRequest(purchase, 2));
        await fixture.Notes.PostAdjustmentAsync(fixture.CreditRequest(purchase.Id, returned.Id));
        await fixture.Expenses.RecordAsync(fixture.ExpenseRequest("Freight / transport", 100));
        await fixture.Expenses.RecordAsync(fixture.ExpenseRequest("Employee salaries", 500));
        await fixture.Expenses.RecordAsync(fixture.ExpenseRequest("Gifts", 50));
        var accounts = new AccountsReportsViewModel(fixture.CreateDatabase);
        await accounts.LoadAsync();
        Assert.False(accounts.HasError, accounts.ErrorMessage);
        Assert.Equal(964m, accounts.PurchaseTotal);
        Assert.Equal(72m, accounts.PurchaseCgst);
        Assert.Equal(72m, accounts.PurchaseSgst);
        Assert.Equal(650m, accounts.ExpenseTotal);
        Assert.Equal(0m, accounts.SupplierPayables);
        Assert.Equal(236m, accounts.SupplierCreditAvailable);
        Assert.Equal(-1850m, accounts.RecordedCashMovement);
        Assert.Equal(800m, accounts.EstimatedStockValue);
        Assert.Contains(accounts.RecentActivity, row => row.Type == "Expense");
        Assert.Contains(accounts.RecentActivity, row => row.Type == "Supplier credit note");
        var overview = new OverviewViewModel(_ => Task.CompletedTask, fixture.CreateDatabase);
        await overview.LoadAsync();
        Assert.False(overview.HasError, overview.ErrorMessage);
        Assert.Equal(964m, overview.PurchaseTotal);
        Assert.Equal(650m, overview.ExpenseTotal);
        Assert.Equal(236m, overview.SupplierCreditAvailable);
        Assert.Equal(0m, overview.Payables);
    }

    [Fact]
    public async Task InternalReturnDoesNotAdjustTaxBeforeSupplierCreditIsRecorded()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        await fixture.Notes.PostReturnAsync(fixture.ReturnRequest(purchase, 2));
        var accounts = new AccountsReportsViewModel(fixture.CreateDatabase);
        await accounts.LoadAsync();
        Assert.Equal(90m, accounts.PurchaseCgst);
        Assert.Equal(964m, accounts.PurchaseTotal);
    }

    [Fact]
    public async Task SupplierNotesScreenPostsAndLinksReturnsAndExpensesScreenRecordsSalary()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var notes = new SupplierNotesViewModel(fixture.CreateDatabase, () => true);
        await notes.LoadAsync();
        notes.SelectedPurchase = Assert.Single(notes.Purchases);
        Assert.Single(notes.ReturnLines).Quantity = 2;
        notes.Reason = "Damaged goods";
        await notes.SaveCommand.ExecuteAsync(null);
        Assert.False(notes.HasError, notes.ErrorMessage);
        Assert.Equal(1, notes.PendingCreditCount);
        Assert.Single(notes.RecentNotes);
        notes.IsReturnMode = false;
        notes.SelectedReturn = notes.ReturnOptions.Single(option => option.Id > 0);
        notes.SupplierReference = "CREDIT-123";
        await notes.SaveCommand.ExecuteAsync(null);
        Assert.False(notes.HasError, notes.ErrorMessage);
        Assert.Equal(0, notes.PendingCreditCount);
        Assert.Equal(2, notes.RecentNotes.Count);
        Assert.Equal(964m, Assert.Single(notes.Purchases).Balance);
        var expenses = new ExpensesViewModel(fixture.CreateDatabase, () => true)
        { Category = "Employee salaries", Payee = "Employee", Description = "Monthly salary", Amount = 1500 };
        await expenses.SaveExpenseCommand.ExecuteAsync(null);
        Assert.False(expenses.HasError, expenses.ErrorMessage);
        Assert.Equal(1500m, expenses.SalariesTotal);
        Assert.Equal("Employee salaries", Assert.Single(expenses.ExpenseRows).Category);
    }

    [Fact]
    public async Task PurchaseEntryFeedsTheReturnWorkflowAndKeepsItsLocalDate()
    {
        using var fixture = new FinanceFixture();
        await fixture.SeedPurchaseAsync();
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => true);
        await vm.LoadAsync();
        vm.SupplierName = "Second supplier";
        vm.SellerStateCode = "27"; vm.SupplierStateCode = "27";
        vm.PurchaseDate = DateTime.Today;
        vm.SelectedProduct = Assert.Single(vm.Products);
        vm.AddSelectedProductCommand.Execute(null);
        vm.Lines[0].Quantity = 3;
        await vm.SavePurchaseCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        var invoice = await saved.PurchaseInvoices.SingleAsync(item => item.SupplierName == "Second supplier");
        Assert.Equal(DateTime.Today, invoice.PurchasedAtUtc.ToLocalTime().Date);
        await vm.ShowSupplierNotesCommand.ExecuteAsync(null);
        Assert.False(vm.SupplierNotes.HasError, vm.SupplierNotes.ErrorMessage);
        vm.SupplierNotes.SelectedPurchase = vm.SupplierNotes.Purchases.Single(item => item.Id == invoice.Id);
        Assert.Equal(3m, Assert.Single(vm.SupplierNotes.ReturnLines).Remaining);
    }

    [Fact]
    public async Task PurchaseTabsPreserveTheDraftAndKeepOneEditorVisible()
    {
        using var fixture = new FinanceFixture();
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => true)
            { SupplierName = "Draft supplier", SupplierStateCode = "27", SellerStateCode = "27" };
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[0].UnitPrice = 150;
        vm.Lines[0].GstRatePercent = 18;
        Assert.Equal(27m, vm.TotalGst);
        Assert.Equal("1 item", vm.LineCountLabel);
        await vm.ShowHistoryCommand.ExecuteAsync(null);
        Assert.True(vm.IsHistoryTab);
        Assert.False(vm.IsInvoicesTab);
        await vm.ShowSupplierNotesCommand.ExecuteAsync(null);
        Assert.True(vm.IsSupplierNotesTab);
        Assert.False(vm.IsHistoryTab);
        await vm.ShowInvoicesCommand.ExecuteAsync(null);
        Assert.True(vm.IsInvoicesTab);
        Assert.False(vm.IsSupplierNotesTab);
        Assert.Equal("Draft supplier", vm.SupplierName);
        Assert.Equal(150m, Assert.Single(vm.Lines).UnitPrice);
    }

    [Fact]
    public void SalesHistoryKeepsInvoiceValuesAndSummaryTotals()
    {
        var vm = new SalesViewModel { SellerStateCode = "27", PlaceOfSupplyStateCode = "27" };
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[0].Quantity = 2;
        vm.Lines[0].UnitPrice = 100;
        vm.Lines[0].GstRatePercent = 18;
        vm.ShowInvoiceHistoryCommand.Execute(null);
        Assert.False(vm.IsInvoiceEditor);
        vm.ShowInvoiceEditorCommand.Execute(null);
        Assert.True(vm.IsInvoiceEditor);
        Assert.Equal(36m, vm.TotalGst);
        Assert.Equal(236m, vm.GrandTotal);
        Assert.Equal(2m, Assert.Single(vm.Lines).Quantity);
    }

    [Fact]
    public async Task ReadOnlyLicenseBlocksSupplierNotesAndExpenseWrites()
    {
        using var fixture = new FinanceFixture();
        var purchase = await fixture.SeedPurchaseAsync();
        var notes = new SupplierNotesService(fixture.CreateDatabase, () => false);
        var expenses = new ExpensesService(fixture.CreateDatabase, () => false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => notes.PostReturnAsync(fixture.ReturnRequest(purchase, 1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => notes.PostAdjustmentAsync(fixture.CreditRequest(purchase.Id, null)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => expenses.RecordAsync(fixture.ExpenseRequest("Gifts", 10)));
        var expense = await fixture.Expenses.RecordAsync(fixture.ExpenseRequest("Gifts", 10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => expenses.VoidAsync(expense.Id, "Correction"));
    }

    [Fact]
    public async Task UpgradeAddsFinancialTablesWithoutLosingExistingPurchases()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
        using var database = new HisabProDbContext(options);
        var migrator = database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261103055326_AddCustomerCreditNotesAndWhatsAppConsent");
        await database.Database.ExecuteSqlRawAsync("INSERT INTO PurchaseInvoices (PurchaseNumber,SupplierName,SellerStateCode,SupplierStateCode,PricesIncludeGst,PurchasedAtUtc,TaxableAmount,DiscountAmount,CgstAmount,SgstAmount,IgstAmount,AdditionalCharges,GrandTotal,AmountPaid,PaymentMode) VALUES ('OLD-PUR','Existing supplier','27','27',0,'2026-01-01',100,0,0,0,0,0,100,0,'Credit')");
        await migrator.MigrateAsync();
        Assert.Equal("OLD-PUR", (await database.PurchaseInvoices.SingleAsync()).PurchaseNumber);
        Assert.Empty(await database.SupplierNotes.ToListAsync());
        Assert.Empty(await database.BusinessExpenses.ToListAsync());
        Assert.False(database.Database.HasPendingModelChanges());
    }

    private sealed class FinanceFixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public static DateTime Today => DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Local).ToUniversalTime();
        public SupplierNotesService Notes { get; }
        public ExpensesService Expenses { get; }
        public FinanceFixture()
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            Notes = new(CreateDatabase, () => true);
            Expenses = new(CreateDatabase, () => true);
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<PurchaseInvoice> SeedPurchaseAsync(decimal paid = 0)
        {
            using var database = CreateDatabase();
            var product = new Product { Name = "Item", Sku = "ITEM-1", BaseUnitCode = "each", PurchasePrice = 100,
                Category = new ProductCategory { Name = "General" } };
            database.Products.Add(product);
            await database.SaveChangesAsync();
            var purchase = new PurchaseInvoice
            {
                PurchaseNumber = "PUR-TEST-1", SupplierName = "Supplier", SellerStateCode = "27", SupplierStateCode = "27",
                PurchasedAtUtc = Today.AddDays(-1), TaxableAmount = 1000, CgstAmount = 90, SgstAmount = 90,
                AdditionalCharges = 20, GrandTotal = 1200, AmountPaid = paid, PaymentMode = "Bank transfer"
            };
            purchase.Lines.Add(new PurchaseInvoiceLine { ProductId = product.Id, ItemName = "Item", UnitCode = "each",
                Quantity = 10, UnitPrice = 100, GstRatePercent = 18, TaxableAmount = 1000, CgstAmount = 90, SgstAmount = 90, LineTotal = 1180 });
            database.PurchaseInvoices.Add(purchase);
            database.StockMovements.Add(new StockMovement { ProductId = product.Id, Type = StockMovementType.Purchase,
                QuantityInBaseUnit = 10, BaseUnitCode = "each", Reference = purchase.PurchaseNumber });
            await database.SaveChangesAsync();
            return purchase;
        }
        public SupplierReturnRequest ReturnRequest(PurchaseInvoice purchase, decimal quantity) =>
            new(Guid.NewGuid(), purchase.Id, Today, "Goods returned", [new(purchase.Lines.First().Id, quantity)]);
        public SupplierAdjustmentRequest CreditRequest(int purchaseId, int? returnId) =>
            new(Guid.NewGuid(), purchaseId, SupplierNoteKind.SupplierCredit, Today, "CN-123", "Credit received", 100, 0, 0, 0, returnId);
        public ExpenseRequest ExpenseRequest(string category, decimal amount) =>
            new(Guid.NewGuid(), Today, category, "Payee", "Business expense", amount, "Cash", "RECEIPT-1");
        public void Dispose() => connection.Dispose();
    }
}
