using HisabPro.Core.Inventory;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class PurchaseNewItemTests
{
    [Fact]
    public async Task OnePurchaseCreatesTheProductAndStockAndMakesItAvailableForSaleAndReturn()
    {
        using var fixture = new Fixture();
        var vm = fixture.ViewModel;
        var line = fixture.NewItem("New item", 4, 100);
        line.UnitCode = "box"; line.HsnSac = "1234"; line.SellingPrice = 150; line.GstRatePercent = 18;
        line.DiscountPercent = 10;
        byte[] image = [1, 2, 3];
        line.ProductImage.SetImage(image);
        vm.AmountPaid = 200;
        await vm.SavePurchaseCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Contains("1 new item added to Products & stock", vm.StatusMessage);
        using var database = fixture.CreateDatabase();
        var product = await database.Products.Include(item => item.Category).SingleAsync();
        Assert.Equal("New item", product.Name);
        Assert.Equal("ITEM-0001", product.Sku);
        Assert.Equal("General", product.Category!.Name);
        Assert.Equal("box", product.BaseUnitCode);
        Assert.Equal("1234", product.HsnSac);
        Assert.Equal(100m, product.PurchasePrice);
        Assert.Equal(150m, product.SellingPrice);
        Assert.Equal(18m, product.GstRatePercent);
        var productImage = await database.ProductImages.SingleAsync();
        Assert.Equal(product.Id, productImage.ProductId);
        Assert.Equal(image, productImage.Data);
        var invoice = await database.PurchaseInvoices.Include(item => item.Lines).SingleAsync();
        Assert.Equal(424.8m, invoice.GrandTotal);
        Assert.Equal(200m, invoice.AmountPaid);
        Assert.Equal(product.Id, Assert.Single(invoice.Lines).ProductId);
        var movement = await database.StockMovements.SingleAsync();
        Assert.Equal(StockMovementType.Purchase, movement.Type);
        Assert.Equal(invoice.PurchaseNumber, movement.Reference);
        Assert.Equal(4m, movement.QuantityInBaseUnit);
        Assert.Equal(4m, StockBalance.Calculate([movement]));
        Assert.Empty(vm.Lines);
        Assert.Equal(product.Id, Assert.Single(vm.Products).Id);
        var stock = new ProductStockViewModel(fixture.CreateDatabase, () => true);
        await stock.LoadAsync();
        Assert.Equal(4m, Assert.Single(stock.Products).StockOnHand);
        stock.SelectedStockItem = stock.Products.Single();
        await stock.ProductImage.LoadTask;
        Assert.Equal(image, stock.ProductImage.Data);
        var sales = new SalesViewModel(fixture.CreateDatabase, () => true, _ => Task.CompletedTask);
        await sales.LoadAsync();
        Assert.Equal(product.Id, Assert.Single(sales.Products).Id);
        Assert.Equal(150m, Assert.Single(sales.Products).SellingPrice);
        await vm.ShowSupplierNotesCommand.ExecuteAsync(null);
        vm.SupplierNotes.SelectedPurchase = Assert.Single(vm.SupplierNotes.Purchases);
        Assert.Equal(4m, Assert.Single(vm.SupplierNotes.ReturnLines).Remaining);
        // A second click on Save cannot post the cleared draft again.
        await vm.SavePurchaseCommand.ExecuteAsync(null);
        Assert.Single(await database.PurchaseInvoices.ToListAsync());
        Assert.Single(await database.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task MixedNewExistingAndFreightLinesOnlyReceiveStockForGoods()
    {
        using var fixture = new Fixture();
        var existing = await fixture.SeedProductAsync("Existing", "EXISTING");
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedProduct = Assert.Single(vm.Products);
        vm.AddSelectedProductCommand.Execute(null);
        vm.Lines[0].Quantity = 3; vm.Lines[0].UnitPrice = 20;
        fixture.NewItem("Another item", 5, 10).NewItemSku = "NEW-CODE";
        vm.AddManualLineCommand.Execute(null);
        vm.Lines[2].UnitPrice = 25;
        await vm.SavePurchaseCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var db = fixture.CreateDatabase();
        Assert.Equal(2, await db.Products.CountAsync());
        Assert.Equal(2, await db.StockMovements.CountAsync());
        Assert.Equal(3, await db.PurchaseInvoiceLines.CountAsync());
        Assert.Null((await db.PurchaseInvoiceLines.SingleAsync(line => line.ItemName == "Freight / handling")).ProductId);
        Assert.Equal(135m, (await db.PurchaseInvoices.SingleAsync()).GrandTotal);
        Assert.Equal(20m, (await db.Products.FindAsync(existing.Id))!.PurchasePrice);
        Assert.Equal(35m, (await db.Products.FindAsync(existing.Id))!.SellingPrice);
    }

    [Fact]
    public async Task RemovedNewItemsAndSwitchingTabsDoNotCreateProductsOrStock()
    {
        using var fixture = new Fixture();
        var line = fixture.NewItem("Draft", 2, 10);
        await fixture.ViewModel.ShowHistoryCommand.ExecuteAsync(null);
        await fixture.ViewModel.ShowInvoicesCommand.ExecuteAsync(null);
        Assert.Same(line, Assert.Single(fixture.ViewModel.Lines));
        Assert.True(line.IsNewProduct);
        using var db = fixture.CreateDatabase();
        Assert.Empty(await db.Products.ToListAsync());
        Assert.Empty(await db.StockMovements.ToListAsync());
        line.RemoveCommand.Execute(null);
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.True(fixture.ViewModel.HasError);
        Assert.Empty(await db.Products.ToListAsync());
        Assert.Empty(await db.ProductCategories.ToListAsync());
    }

    [Theory]
    [InlineData("blankName")]
    [InlineData("negativeSellingPrice")]
    [InlineData("longCode")]
    [InlineData("longHsn")]
    public async Task InvalidItemDetailsKeepTheDraftAndWriteNothing(string kind)
    {
        using var fixture = new Fixture();
        var line = fixture.NewItem("Item", 1, 10);
        if (kind == "blankName") line.ItemName = " ";
        if (kind == "negativeSellingPrice") line.SellingPrice = -1;
        if (kind == "longCode") line.NewItemSku = new string('A', 81);
        if (kind == "longHsn") line.HsnSac = new string('1', 13);
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.True(fixture.ViewModel.HasError);
        Assert.Same(line, Assert.Single(fixture.ViewModel.Lines));
        using var db = fixture.CreateDatabase();
        Assert.Empty(await db.Products.ToListAsync());
        Assert.Empty(await db.PurchaseInvoices.ToListAsync());
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingCodesAreRejectedIgnoringCaseIncludingArchivedItems(bool archived)
    {
        using var fixture = new Fixture();
        await fixture.SeedProductAsync("Existing", "EXISTING", !archived);
        fixture.NewItem("Different name", 1, 10).NewItemSku = " existing ";
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.Contains("already used", fixture.ViewModel.ErrorMessage);
        using var db = fixture.CreateDatabase();
        Assert.Single(await db.Products.ToListAsync());
        Assert.Empty(await db.PurchaseInvoices.ToListAsync());
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task MatchingExistingItemCanBeUsedWithoutRetypingThePurchaseValues()
    {
        using var fixture = new Fixture();
        var product = await fixture.SeedProductAsync("Item", "EXISTING");
        await fixture.ViewModel.LoadAsync();
        var line = fixture.NewItem(" item ", 7, 22);
        line.GstRatePercent = 5; line.DiscountPercent = 2;
        Assert.True(line.HasExistingItemSuggestion);
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.Contains("already exists", fixture.ViewModel.ErrorMessage);
        line.UseExistingProductCommand.Execute(null);
        Assert.False(line.IsNewProduct);
        Assert.True(line.IsCatalogItem);
        Assert.False(line.HasExistingItemSuggestion);
        Assert.Equal(product.Id, line.ProductId);
        Assert.Equal(7m, line.Quantity);
        Assert.Equal(22m, line.UnitPrice);
        Assert.Equal(5m, line.GstRatePercent);
        Assert.Equal(2m, line.DiscountPercent);
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        using var db = fixture.CreateDatabase();
        Assert.Single(await db.Products.ToListAsync());
        Assert.Equal(7m, (await db.StockMovements.SingleAsync()).QuantityInBaseUnit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateNewLinesAreRejectedWithoutPartialProducts(bool explicitCodes)
    {
        using var fixture = new Fixture();
        var first = fixture.NewItem("Same item", 1, 10);
        var second = fixture.NewItem(" same ITEM ", 2, 10);
        if (explicitCodes) { first.NewItemSku = "CODE"; second.NewItemSku = " code "; }
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.True(fixture.ViewModel.HasError);
        using var db = fixture.CreateDatabase();
        Assert.Empty(await db.Products.ToListAsync());
        Assert.Empty(await db.ProductCategories.ToListAsync());
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task AutomaticCodesAvoidExistingAndExplicitCodesAndAllowNamedVariantsWithDistinctCodes()
    {
        using var fixture = new Fixture();
        await fixture.SeedProductAsync("Existing", "ITEM-0003");
        fixture.NewItem("Variant", 1, 10).NewItemSku = "ITEM-0002";
        fixture.NewItem("Variant", 1, 20).NewItemSku = "VARIANT-2";
        fixture.NewItem("Automatic one", 1, 30);
        fixture.NewItem("Automatic two", 1, 40);
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        using var db = fixture.CreateDatabase();
        var codes = await db.Products.Select(product => product.Sku).ToListAsync();
        Assert.Equal(5, codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("ITEM-0004", codes);
        Assert.Contains("ITEM-0005", codes);
        Assert.Equal(4, await db.StockMovements.CountAsync());
    }

    [Fact]
    public async Task FailedPurchaseRollsBackProductsCategoryAndStockThenCanRetryTheSameDraft()
    {
        using var fixture = new Fixture();
        var line = fixture.NewItem("Retry item", 3, 10);
        line.ProductImage.SetImage([1, 2, 3]);
        using (var db = fixture.CreateDatabase())
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailPurchase BEFORE INSERT ON PurchaseInvoices BEGIN SELECT RAISE(ABORT, 'Simulated purchase failure'); END;");
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.True(fixture.ViewModel.HasError);
        Assert.Same(line, Assert.Single(fixture.ViewModel.Lines));
        Assert.Null(line.ProductId);
        using (var db = fixture.CreateDatabase())
        {
            Assert.Empty(await db.Products.ToListAsync());
            Assert.Empty(await db.ProductImages.ToListAsync());
            Assert.Empty(await db.ProductCategories.ToListAsync());
            Assert.Empty(await db.PurchaseInvoices.ToListAsync());
            Assert.Empty(await db.StockMovements.ToListAsync());
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER FailPurchase;");
        }
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.False(fixture.ViewModel.HasError, fixture.ViewModel.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Equal("ITEM-0001", (await saved.Products.SingleAsync()).Sku);
        Assert.Equal(3m, (await saved.StockMovements.SingleAsync()).QuantityInBaseUnit);
        Assert.Single(await saved.PurchaseInvoices.ToListAsync());
        Assert.Equal(new byte[] { 1, 2, 3 }, (await saved.ProductImages.SingleAsync()).Data);
    }

    [Fact]
    public async Task ReadOnlyLicenseCannotCreateAnItemThroughAPurchase()
    {
        using var fixture = new Fixture(canWrite: false);
        fixture.NewItem("Read only item", 1, 10);
        await fixture.ViewModel.SavePurchaseCommand.ExecuteAsync(null);
        Assert.True(fixture.ViewModel.HasError);
        using var db = fixture.CreateDatabase();
        Assert.Empty(await db.Products.ToListAsync());
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public PurchasesViewModel ViewModel { get; }
        public Fixture(bool canWrite = true)
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            ViewModel = new(CreateDatabase, () => canWrite)
            { SupplierName = "Supplier", SellerStateCode = "27", SupplierStateCode = "27" };
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public PurchaseLineViewModel NewItem(string name, decimal quantity, decimal price)
        {
            ViewModel.AddNewItemCommand.Execute(null);
            var line = ViewModel.Lines.Last();
            line.ItemName = name; line.Quantity = quantity; line.UnitPrice = price;
            return line;
        }
        public async Task<Product> SeedProductAsync(string name, string sku, bool active = true)
        {
            using var database = CreateDatabase();
            var product = new Product { Name = name, Sku = sku, BaseUnitCode = "each", PurchasePrice = 10,
                SellingPrice = 35, IsActive = active, Category = new ProductCategory { Name = "General" } };
            database.Products.Add(product);
            await database.SaveChangesAsync();
            return product;
        }
        public void Dispose() => connection.Dispose();
    }
}
