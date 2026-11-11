using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class PurchaseHistoryTests
{
    [Fact]
    public async Task OpensCompleteSavedPurchaseSnapshotsInReadOnlyModeWithoutChangingRecords()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Original item", "ITEM");
        var invoice = await fixture.PurchaseAsync("PUR-ONE", "Original supplier", product, 12.3456m, 3, gst: 18, discount: 5);
        using (var database = fixture.CreateDatabase())
        {
            var saved = await database.PurchaseInvoices.Include(item => item.Lines).SingleAsync();
            saved.Lines.Add(new PurchaseInvoiceLine { ItemName = "Freight", UnitCode = "charge", Quantity = 1,
                UnitPrice = 20, TaxableAmount = 20, LineTotal = 20 });
            saved.AdditionalCharges = 10; saved.TaxableAmount += 20; saved.GrandTotal += 30; saved.AmountPaid = 5;
            var changed = await database.Products.SingleAsync(); changed.Name = "Renamed item"; changed.PurchasePrice = 999;
            await database.SaveChangesAsync();
        }
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => false);
        await vm.ShowHistoryCommand.ExecuteAsync(null);
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentPurchases).OpenCommand).ExecuteAsync(null);
        var details = vm.HistoryBrowser.InvoiceDetails!;
        Assert.False(vm.HistoryBrowser.HasError, vm.HistoryBrowser.ErrorMessage);
        Assert.Equal(invoice.Id, details.Id);
        Assert.Equal("Original supplier", details.SupplierName);
        Assert.Equal("SUP-PUR-ONE", details.SupplierInvoiceNumber);
        Assert.Equal("27ABCDE1234F1Z5", details.SupplierGstin);
        Assert.Equal("27", details.SupplierStateCode);
        Assert.Equal("27", details.SellerStateCode);
        var line = details.Items.Single(item => item.ProductId == product.Id);
        Assert.Equal("Original item", line.ItemName);
        Assert.Equal(12.3456m, line.UnitPrice);
        Assert.Equal(3, line.Quantity);
        Assert.Equal("1234", line.HsnSac);
        Assert.Equal(5, line.DiscountPercent);
        Assert.Equal(18, line.GstRatePercent);
        Assert.Contains("₹12.3456", line.QuantityAndRate);
        Assert.True(line.CanShowSuppliers);
        Assert.False(details.Items.Single(item => item.ItemName == "Freight").CanShowSuppliers);
        Assert.Equal(10, details.AdditionalCharges);
        Assert.Equal(5, details.AmountPaid);
        Assert.Equal(invoice.GrandTotal + 30 - 5, details.Balance);
        Assert.Equal(invoice.CgstAmount, details.CgstAmount);
        Assert.Equal(invoice.SgstAmount, details.SgstAmount);
        Assert.Equal(invoice.IgstAmount, details.IgstAmount);
        using var check = fixture.CreateDatabase();
        Assert.Equal(1, await check.PurchaseInvoices.CountAsync());
        Assert.Equal(2, await check.PurchaseInvoiceLines.CountAsync());
        Assert.Empty(await check.StockMovements.ToListAsync());
        Assert.Equal(999m, (await check.Products.SingleAsync()).PurchasePrice);
    }

    [Fact]
    public async Task ItemHistoryUsesProductIdentityAndEverySavedPurchaseInsteadOfCurrentProductPrice()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Same name", "A");
        var other = await fixture.ProductAsync("Same name", "B");
        for (var index = 0; index < 12; index++)
            await fixture.PurchaseAsync("P" + index, "Supplier " + index % 2, product, 10 + index,
                date: DateTime.UtcNow.AddDays(index - 20), gstin: null);
        await fixture.PurchaseAsync("OTHER", "Wrong supplier", other, 999, gstin: null);
        await fixture.PurchaseAsync("MANUAL", "Manual charge supplier", null, 888, gstin: null);
        var browser = new PurchaseHistoryBrowserViewModel(fixture.CreateDatabase);
        await browser.OpenItemAsync(product.Id);
        Assert.False(browser.HasError, browser.ErrorMessage);
        var history = browser.ItemHistory!;
        Assert.Equal(12, history.Purchases.Count);
        Assert.Equal(2, history.Suppliers.Count);
        Assert.DoesNotContain(history.Purchases, row => row.SupplierName.Contains("Wrong") || row.SupplierName.Contains("Manual"));
        Assert.Equal(21, history.Purchases.First().UnitPrice);
        Assert.Equal(20, history.Suppliers.Single(row => row.SupplierName == "Supplier 0").LatestPurchase.UnitPrice);
        Assert.Equal(21, history.Suppliers.Single(row => row.SupplierName == "Supplier 1").LatestPurchase.UnitPrice);
    }

    [Fact]
    public async Task SupplierRatesSeparateUnitsAndGstBasisAndUseGstinToKeepSupplierRenamesTogether()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        await fixture.PurchaseAsync("OLD", "Old supplier name", product, 100, date: DateTime.UtcNow.AddDays(-10));
        await fixture.PurchaseAsync("LATEST", "New supplier name", product, 120, discount: 10, date: DateTime.UtcNow.AddDays(-2));
        await fixture.PurchaseAsync("INCLUSIVE", "New supplier name", product, 141.6m, inclusive: true, gst: 18);
        var box = await fixture.PurchaseAsync("BOX", "New supplier name", product, 1000);
        using (var database = fixture.CreateDatabase())
        {
            (await database.PurchaseInvoiceLines.SingleAsync(line => line.PurchaseInvoiceId == box.Id)).UnitCode = "box";
            await database.SaveChangesAsync();
        }
        var browser = new PurchaseHistoryBrowserViewModel(fixture.CreateDatabase);
        await browser.OpenItemAsync(product.Id);
        var history = browser.ItemHistory!;
        Assert.Equal(3, history.Suppliers.Count);
        var regular = history.Suppliers.Single(row => row.LatestPurchase.UnitCode == "each" && !row.LatestPurchase.PricesIncludeGst);
        Assert.Equal("New supplier name", regular.SupplierName);
        Assert.Equal(2, regular.PurchaseLineCount);
        Assert.Equal(120, regular.LatestPurchase.UnitPrice);
        Assert.Contains("₹108.00", regular.NetRateLabel);
        var included = history.Suppliers.Single(row => row.LatestPurchase.PricesIncludeGst);
        Assert.Equal(141.6m, included.LatestPurchase.UnitPrice);
        Assert.Contains("GST included", included.RateBasis);
        Assert.Contains("₹120.00", included.NetRateLabel);
        Assert.Contains(history.Suppliers, row => row.RateLabel.Contains("/ box"));
    }

    [Fact]
    public async Task ReturnAndAcknowledgingCreditAreShownWithoutDoubleCountingBalanceOrReturnedQuantity()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        var invoice = await fixture.PurchaseAsync("RETURNED", "Supplier", product, 10, 10);
        using (var database = fixture.CreateDatabase())
        {
            (await database.PurchaseInvoices.SingleAsync()).AmountPaid = 100;
            var returned = new SupplierNote { OperationId = Guid.NewGuid(), PurchaseInvoiceId = invoice.Id,
                NoteNumber = "RETURN", Reason = "Damaged", Kind = SupplierNoteKind.PurchaseReturnDebit, TotalAmount = 20, DocumentDateUtc = DateTime.UtcNow };
            var lineId = (await database.PurchaseInvoiceLines.SingleAsync()).Id;
            returned.Lines.Add(new SupplierNoteLine { PurchaseInvoiceLineId = lineId, ProductId = product.Id,
                ItemName = "Item", UnitCode = "each", Quantity = 2, TotalAmount = 20, TaxableAmount = 20 });
            database.SupplierNotes.Add(returned);
            await database.SaveChangesAsync();
            var credit = new SupplierNote { OperationId = Guid.NewGuid(), PurchaseInvoiceId = invoice.Id,
                RelatedReturnNoteId = returned.Id, NoteNumber = "CREDIT", SupplierDocumentNumber = "CN-1", Reason = "Return accepted",
                Kind = SupplierNoteKind.SupplierCredit, TotalAmount = 20, DocumentDateUtc = DateTime.UtcNow };
            credit.Lines.Add(new SupplierNoteLine { PurchaseInvoiceLineId = lineId, ProductId = product.Id,
                ItemName = "Item", UnitCode = "each", Quantity = 2, TotalAmount = 20, TaxableAmount = 20 });
            database.SupplierNotes.Add(credit); await database.SaveChangesAsync();
        }
        var browser = new PurchaseHistoryBrowserViewModel(fixture.CreateDatabase);
        await browser.OpenInvoiceAsync(invoice.Id);
        Assert.Equal(-20, browser.InvoiceDetails!.Balance);
        Assert.Equal("Supplier credit available", browser.InvoiceDetails.BalanceLabel);
        Assert.Equal(2, browser.InvoiceDetails.Notes.Count);
        Assert.Equal(2, Assert.Single(browser.InvoiceDetails.Items).ReturnedQuantity);
        Assert.Equal(10, Assert.Single(browser.InvoiceDetails.Items).Quantity);
        await browser.OpenItemAsync(product.Id);
        Assert.Equal(2, Assert.Single(browser.ItemHistory!.Purchases).ReturnedQuantity);
        Assert.Equal(10, Assert.Single(browser.ItemHistory.Purchases).UnitPrice);
        using var check = fixture.CreateDatabase();
        Assert.Equal(2, await check.SupplierNotes.CountAsync());
        Assert.Empty(await check.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task ArchivedAndUnpurchasedItemsHaveReadableEmptyHistory()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Archived item", "ARCHIVED", active: false);
        var browser = new PurchaseHistoryBrowserViewModel(fixture.CreateDatabase);
        await browser.OpenItemAsync(product.Id);
        Assert.True(browser.IsOpen);
        Assert.True(browser.ItemHistory!.IsArchived);
        Assert.False(browser.ItemHistory.HasPurchases);
        Assert.Empty(browser.ItemHistory.Suppliers);
        Assert.False(browser.HasError);
        browser.BackCommand.Execute(null);
        Assert.False(browser.IsOpen);
    }

    [Fact]
    public async Task PurchaseAndItemLinksNavigateBackToTheSamePagesWithoutMutatingThePurchaseDraftOrSearch()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        var invoice = await fixture.PurchaseAsync("P1", "Supplier", product, 10);
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => false);
        await vm.LoadAsync();
        vm.SupplierName = "Unfinished supplier"; vm.SupplierInvoiceNumber = "UNFINISHED";
        vm.AddManualLineCommand.Execute(null); vm.Lines[0].UnitPrice = 23;
        var draft = vm.Lines[0];
        await vm.ShowHistoryCommand.ExecuteAsync(null);
        vm.HistorySearchText = "P1";
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentPurchases).OpenCommand).ExecuteAsync(null);
        var browser = vm.HistoryBrowser; var original = browser.InvoiceDetails!;
        await ((IAsyncRelayCommand)Assert.Single(original.Items).OpenItemCommand!).ExecuteAsync(null);
        var history = browser.ItemHistory!;
        await ((IAsyncRelayCommand)Assert.Single(history.Purchases).OpenInvoiceCommand).ExecuteAsync(null);
        Assert.Equal(invoice.Id, browser.InvoiceDetails!.Id);
        browser.BackCommand.Execute(null); Assert.Same(history, browser.ItemHistory);
        browser.BackCommand.Execute(null); Assert.Same(original, browser.InvoiceDetails);
        browser.BackCommand.Execute(null); Assert.False(browser.IsOpen);
        Assert.Equal("P1", vm.HistorySearchText);
        Assert.Same(draft, Assert.Single(vm.Lines));
        Assert.Equal(23, draft.UnitPrice);
        Assert.Equal("Unfinished supplier", vm.SupplierName);
        Assert.Equal("UNFINISHED", vm.SupplierInvoiceNumber);
    }

    [Fact]
    public async Task MissingRecordsShowAnErrorAndKeepTheCurrentPageAndDatabaseUntouched()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        var browser = new PurchaseHistoryBrowserViewModel(fixture.CreateDatabase);
        await browser.OpenInvoiceAsync(int.MaxValue);
        Assert.True(browser.HasError);
        Assert.Null(browser.InvoiceDetails);
        browser.BackCommand.Execute(null); Assert.False(browser.IsOpen);
        await browser.OpenItemAsync(product.Id); var page = browser.ItemHistory;
        await browser.OpenItemAsync(int.MaxValue);
        Assert.True(browser.HasError);
        Assert.Same(page, browser.ItemHistory);
        browser.CloseCommand.Execute(null);
        Assert.False(browser.IsOpen);
        Assert.Null(browser.CurrentPage);
        using var check = fixture.CreateDatabase(); Assert.Empty(await check.PurchaseInvoices.ToListAsync());
    }

    [Fact]
    public async Task PurchaseHistoryIncludesOlderBillsAndFiltersBySupplierAndSupplierBillNumber()
    {
        using var fixture = new Fixture();
        for (var index = 0; index < 14; index++)
            await fixture.PurchaseAsync("P" + index, index == 0 ? "Older supplier" : "New supplier", null, 10, date: DateTime.UtcNow.AddDays(-index));
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => false);
        await vm.ShowHistoryCommand.ExecuteAsync(null);
        Assert.Equal(14, vm.RecentPurchases.Count);
        vm.HistorySearchText = "SUP-P13";
        await ((IAsyncRelayCommand)Assert.Single(vm.RecentPurchases).OpenCommand).ExecuteAsync(null);
        Assert.Equal("P13", vm.HistoryBrowser.InvoiceDetails!.PurchaseNumber);
        vm.HistorySearchText = "older supplier"; Assert.Single(vm.RecentPurchases);
        vm.HistorySearchText = "Missing"; Assert.False(vm.HasRecentPurchases);
        Assert.Contains("No purchases match", vm.EmptyHistoryMessage);
    }

    [Fact]
    public async Task LatestPurchaseOnTheSameDayUsesTheNewestBillInsteadOfAnArbitraryRate()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        var day = DateTime.SpecifyKind(new DateTime(2026, 11, 1), DateTimeKind.Utc);
        await fixture.PurchaseAsync("FIRST", "Supplier", product, 50, date: day);
        var latest = await fixture.PurchaseAsync("SECOND", "Supplier", product, 60, date: day);
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => false);
        await vm.ShowHistoryCommand.ExecuteAsync(null);
        Assert.Equal(latest.Id, vm.RecentPurchases.First().Id);
        await vm.HistoryBrowser.OpenItemAsync(product.Id);
        Assert.Equal(latest.Id, Assert.Single(vm.HistoryBrowser.ItemHistory!.Suppliers).LatestPurchase.InvoiceId);
        Assert.Equal(60, Assert.Single(vm.HistoryBrowser.ItemHistory.Suppliers).LatestPurchase.UnitPrice);
    }

    [Fact]
    public async Task StockItemRatesDoNotOverwriteUnsavedProductEditsOrRequireAWriteLicense()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        await fixture.PurchaseAsync("P1", "Supplier", product, 10);
        var stock = new ProductStockViewModel(fixture.CreateDatabase, () => false);
        await stock.LoadAsync();
        stock.SelectedStockItem = Assert.Single(stock.Products);
        stock.ProductName = "Unsaved edit"; stock.PurchasePrice = 987;
        Assert.True(stock.HasUnsavedChanges);
        await stock.ShowPurchaseHistoryCommand.ExecuteAsync(null);
        Assert.Equal(product.Id, stock.HistoryBrowser.ItemHistory!.ProductId);
        stock.HistoryBrowser.CloseCommand.Execute(null);
        Assert.Equal("Unsaved edit", stock.ProductName);
        Assert.Equal(987, stock.PurchasePrice);
        Assert.True(stock.HasUnsavedChanges);
        using var check = fixture.CreateDatabase(); Assert.Equal("Item", (await check.Products.SingleAsync()).Name);
    }

    [Fact]
    public async Task ExistingPurchaseLinesAndReusedNewItemSuggestionsLinkToTheirOwnHistory()
    {
        using var fixture = new Fixture();
        var product = await fixture.ProductAsync("Item", "A");
        await fixture.PurchaseAsync("P1", "Supplier", product, 10);
        var vm = new PurchasesViewModel(fixture.CreateDatabase, () => false);
        await vm.LoadAsync();
        vm.SelectedProduct = Assert.Single(vm.Products); vm.AddSelectedProductCommand.Execute(null);
        await ((IAsyncRelayCommand)vm.Lines[0].OpenPurchaseHistoryCommand!).ExecuteAsync(null);
        Assert.Equal(product.Id, vm.HistoryBrowser.ItemHistory!.ProductId);
        vm.HistoryBrowser.CloseCommand.Execute(null);
        vm.AddNewItemCommand.Execute(null); var line = vm.Lines.Last(); line.ItemName = "Item";
        line.UseExistingProductCommand.Execute(null);
        await ((IAsyncRelayCommand)line.OpenPurchaseHistoryCommand!).ExecuteAsync(null);
        Assert.Equal(product.Id, vm.HistoryBrowser.ItemHistory!.ProductId);
        Assert.Equal(2, vm.Lines.Count);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public Fixture()
        {
            connection.Open(); options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase(); database.Database.Migrate();
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<Product> ProductAsync(string name, string code, bool active = true)
        {
            using var database = CreateDatabase();
            var category = await database.ProductCategories.FirstOrDefaultAsync() ?? new ProductCategory { Name = "General" };
            var product = new Product { Name = name, Sku = code, BaseUnitCode = "each", HsnSac = "1234", IsActive = active,
                PurchasePrice = 777, Category = category };
            database.Products.Add(product); await database.SaveChangesAsync(); return product;
        }
        public async Task<PurchaseInvoice> PurchaseAsync(string number, string supplier, Product? product, decimal rate,
            decimal quantity = 1, decimal gst = 0, decimal discount = 0, bool inclusive = false, DateTime? date = null, string? gstin = "27ABCDE1234F1Z5")
        {
            using var database = CreateDatabase();
            var amounts = GstCalculator.CalculateLine(quantity, rate, discount, gst, inclusive, false);
            var invoice = new PurchaseInvoice { PurchaseNumber = number, SupplierName = supplier, SupplierInvoiceNumber = "SUP-" + number,
                SupplierGstin = gstin, SellerStateCode = "27", SupplierStateCode = "27", PricesIncludeGst = inclusive,
                PurchasedAtUtc = date ?? DateTime.UtcNow, TaxableAmount = amounts.TaxableAmount, CgstAmount = amounts.CgstAmount,
                SgstAmount = amounts.SgstAmount, IgstAmount = amounts.IgstAmount, GrandTotal = amounts.TotalAmount,
                DiscountAmount = GstCalculator.RoundCurrency(quantity * rate * discount / 100), PaymentMode = "Credit" };
            invoice.Lines.Add(new PurchaseInvoiceLine { ProductId = product?.Id, ItemName = product?.Name ?? "Same name", UnitCode = product?.BaseUnitCode ?? "charge",
                HsnSac = product?.HsnSac, Quantity = quantity, UnitPrice = rate, DiscountPercent = discount, GstRatePercent = gst,
                TaxableAmount = amounts.TaxableAmount, CgstAmount = amounts.CgstAmount, SgstAmount = amounts.SgstAmount,
                IgstAmount = amounts.IgstAmount, LineTotal = amounts.TotalAmount });
            database.PurchaseInvoices.Add(invoice); await database.SaveChangesAsync(); return invoice;
        }
        public void Dispose() => connection.Dispose();
    }
}
