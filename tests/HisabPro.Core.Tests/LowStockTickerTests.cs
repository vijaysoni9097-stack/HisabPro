using HisabPro.Core.Inventory;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class LowStockTickerTests
{
    [Fact]
    public async Task IncludesOnlyActiveItemsAtOrBelowTheirConfiguredReorderLevelIncludingZeroStock()
    {
        using var fixture = new Fixture();
        await fixture.AddProductAsync("Below", "BELOW", 2, 5);
        await fixture.AddProductAsync("At limit", "AT", 5, 5);
        await fixture.AddProductAsync("Above", "ABOVE", 6, 5);
        await fixture.AddProductAsync("Archived", "ARCHIVED", 1, 5, active: false);
        await fixture.AddProductAsync("No reorder level", "NO-LIMIT", 0, 0);
        await fixture.AddProductAsync("No movements", "EMPTY", null, 5);
        await fixture.ViewModel.RefreshAsync();
        var vm = fixture.ViewModel;
        Assert.True(vm.HasLowStockItems, vm.LastRefreshError);
        Assert.Equal(3, vm.Items.Count);
        Assert.Contains(vm.Items, item => item.Sku == "EMPTY" && item.QuantityOnHand == 0);
        Assert.Contains(vm.Items, item => item.Sku == "AT" && item.QuantityOnHand == 5);
        Assert.DoesNotContain(vm.Items, item => item.Sku is "ABOVE" or "ARCHIVED" or "NO-LIMIT");
        Assert.Equal("Low stock (3)", vm.AlertLabel);
        Assert.Contains("Below (BELOW): 2 each left", vm.TickerText);
        using var database = fixture.CreateDatabase();
        Assert.Equal(6, await database.Products.CountAsync());
        Assert.Equal(5, await database.StockMovements.CountAsync());
        Assert.Empty(await database.PurchaseInvoices.ToListAsync());
    }

    [Fact]
    public async Task IncludesEveryLowStockItemWithoutTheOverviewEightItemLimitAndDistinguishesNamesByCode()
    {
        using var fixture = new Fixture();
        for (var index = 0; index < 12; index++)
            await fixture.AddProductAsync("Same name", $"CODE-{index:00}", 1, 5);
        await fixture.ViewModel.RefreshAsync();
        Assert.Null(fixture.ViewModel.LastRefreshError);
        Assert.Equal(12, fixture.ViewModel.Items.Count);
        Assert.All(fixture.ViewModel.Items, item => Assert.Contains(item.Sku, fixture.ViewModel.TickerText));
    }

    [Fact]
    public async Task UsesTheStockLedgerSignRulesAndKeepsFractionalAndNegativeQuantities()
    {
        using var fixture = new Fixture();
        var product = await fixture.AddProductAsync("Measured item", "MEASURED", null, 10);
        var movements = new[]
        {
            Move(StockMovementType.Opening, -10.1234m), Move(StockMovementType.Purchase, 2.0001m),
            Move(StockMovementType.Sale, -8.4321m), Move(StockMovementType.SalesReturn, -1.2345m),
            Move(StockMovementType.PurchaseReturn, 2m), Move(StockMovementType.Adjustment, -5m),
            Move(StockMovementType.TransferIn, -1m), Move(StockMovementType.TransferOut, -1m),
            Move(StockMovementType.Damage, 1m)
        };
        using (var database = fixture.CreateDatabase())
        {
            database.StockMovements.AddRange(movements);
            await database.SaveChangesAsync();
        }
        await fixture.ViewModel.RefreshAsync();
        Assert.Null(fixture.ViewModel.LastRefreshError);
        var item = Assert.Single(fixture.ViewModel.Items);
        Assert.Equal(StockBalance.Calculate(movements), item.QuantityOnHand);
        Assert.True(item.QuantityOnHand < 0);
        Assert.Contains(item.QuantityOnHand.ToString("0.####"), fixture.ViewModel.TickerText);
        StockMovement Move(StockMovementType type, decimal quantity) => new()
        { ProductId = product.Id, Type = type, QuantityInBaseUnit = quantity, BaseUnitCode = "each", Reference = "TEST" };
    }

    [Fact]
    public async Task ReplenishingArchivingAndChangingReorderLevelsUpdateOrHideTheTicker()
    {
        using var fixture = new Fixture();
        var product = await fixture.AddProductAsync("Item", "ITEM", 2, 5);
        var vm = fixture.ViewModel;
        await vm.RefreshAsync();
        Assert.True(vm.HasLowStockItems, vm.LastRefreshError);
        using (var database = fixture.CreateDatabase())
        {
            database.StockMovements.Add(new StockMovement { ProductId = product.Id, Type = StockMovementType.Purchase,
                QuantityInBaseUnit = 4, BaseUnitCode = "each", Reference = "RECEIVED" });
            await database.SaveChangesAsync();
        }
        await vm.RefreshAsync();
        Assert.False(vm.HasLowStockItems);
        Assert.Empty(vm.TickerText);
        using (var database = fixture.CreateDatabase())
        {
            (await database.Products.SingleAsync()).ReorderLevel = 7;
            await database.SaveChangesAsync();
        }
        await vm.RefreshAsync();
        Assert.True(vm.HasLowStockItems);
        Assert.Equal(6m, Assert.Single(vm.Items).QuantityOnHand);
        using (var database = fixture.CreateDatabase())
        {
            (await database.Products.SingleAsync()).IsActive = false;
            await database.SaveChangesAsync();
        }
        await vm.RefreshAsync();
        Assert.False(vm.HasLowStockItems);
        Assert.Empty(vm.Items);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public LowStockTickerViewModel ViewModel { get; }
        public Fixture()
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            ViewModel = new(CreateDatabase);
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task<Product> AddProductAsync(string name, string code, decimal? quantity, decimal reorderLevel, bool active = true)
        {
            using var database = CreateDatabase();
            var category = await database.ProductCategories.FirstOrDefaultAsync() ?? new ProductCategory { Name = "General" };
            var product = new Product { Name = name, Sku = code, BaseUnitCode = "each", ReorderLevel = reorderLevel,
                IsActive = active, Category = category };
            database.Products.Add(product);
            if (quantity.HasValue) database.StockMovements.Add(new StockMovement { Product = product,
                Type = StockMovementType.Opening, QuantityInBaseUnit = quantity.Value, BaseUnitCode = "each", Reference = "OPENING" });
            await database.SaveChangesAsync();
            return product;
        }
        public void Dispose() => connection.Dispose();
    }
}
