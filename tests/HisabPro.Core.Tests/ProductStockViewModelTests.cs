using System.Text.Json;
using HisabPro.Core.Inventory;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ProductStockViewModelTests
{
    private static readonly byte[] ImageBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aCKsAAAAASUVORK5CYII=");

    [Fact]
    public async Task CreatesReopensReplacesAndRemovesAProductImage()
    {
        using var fixture = new InventoryFixture();
        var vm = fixture.ViewModel;
        vm.ProductName = "With photo";
        vm.ProductImage.SetImage(ImageBytes);
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.False(vm.HasUnsavedChanges);
        using (var database = fixture.CreateDatabase())
            Assert.Equal(ImageBytes, (await database.ProductImages.SingleAsync()).Data);

        var reopened = new ProductStockViewModel(fixture.CreateDatabase, () => true);
        await reopened.LoadAsync();
        reopened.SelectedStockItem = Assert.Single(reopened.Products);
        await reopened.ProductImage.LoadTask;
        Assert.Equal(ImageBytes, reopened.ProductImage.Data);
        Assert.False(reopened.HasUnsavedChanges);
        var replacement = ImageBytes.Concat(new byte[] { 0 }).ToArray();
        reopened.ProductImage.SetImage(replacement);
        Assert.True(reopened.HasUnsavedChanges);
        await reopened.SaveProductCommand.ExecuteAsync(null);
        Assert.False(reopened.HasError, reopened.ErrorMessage);
        using (var database = fixture.CreateDatabase())
            Assert.Equal(replacement, (await database.ProductImages.SingleAsync()).Data);

        reopened.ProductImage.RemoveImageCommand.Execute(null);
        await reopened.SaveProductCommand.ExecuteAsync(null);
        Assert.False(reopened.HasError, reopened.ErrorMessage);
        Assert.False(reopened.ProductImage.HasImage);
        Assert.False(reopened.HasUnsavedChanges);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.ProductImages.ToListAsync());
        Assert.Single(await saved.Products.ToListAsync());
    }

    [Fact]
    public async Task ImageOnlyChangesAreProtectedAndDiscardRestoresTheSavedImage()
    {
        using var fixture = new InventoryFixture();
        var (first, second) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        await vm.ProductImage.LoadTask;
        vm.ProductImage.SetImage(ImageBytes);
        await vm.SaveProductCommand.ExecuteAsync(null);
        vm.ProductImage.RemoveImageCommand.Execute(null);
        Assert.True(vm.HasUnsavedChanges);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.False(vm.ProductImage.HasImage);
        Assert.True(vm.HasUnsavedChanges);
        vm.DiscardProductChangesCommand.Execute(null);
        await vm.ProductImage.LoadTask;
        Assert.Equal(ImageBytes, vm.ProductImage.Data);
        Assert.False(vm.HasUnsavedChanges);

        vm.ProductImage.RemoveImageCommand.Execute(null);
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == second.Id);
        Assert.True(vm.HasPendingNavigation);
        Assert.Equal(first.Id, vm.EditedProduct!.Id);
        vm.DiscardProductChangesCommand.Execute(null);
        await vm.ProductImage.LoadTask;
        Assert.Equal(second.Id, vm.EditedProduct!.Id);
        Assert.False(vm.ProductImage.HasImage);
        Assert.False(vm.HasUnsavedChanges);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(first.Id, (await saved.ProductImages.SingleAsync()).ProductId);
    }

    [Fact]
    public async Task CanAddImageLaterAndEditingOtherFieldsPreservesIt()
    {
        using var fixture = new InventoryFixture();
        await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.First();
        await vm.ProductImage.LoadTask;
        Assert.False(vm.ProductImage.HasImage);
        vm.ProductImage.SetImage(ImageBytes);
        await vm.SaveProductCommand.ExecuteAsync(null);
        vm.ProductName = "Renamed";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(ImageBytes, (await saved.ProductImages.SingleAsync()).Data);
        Assert.Equal(2, await saved.Products.CountAsync());
    }

    [Fact]
    public async Task ReadOnlyLicenseCannotChangeImages()
    {
        using var fixture = new InventoryFixture();
        await fixture.SeedAsync();
        var vm = new ProductStockViewModel(fixture.CreateDatabase, () => false);
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.First();
        await vm.ProductImage.LoadTask;
        vm.ProductImage.SetImage(ImageBytes);
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        using var saved = fixture.CreateDatabase();
        Assert.Empty(await saved.ProductImages.ToListAsync());
    }

    [Fact]
    public async Task CreatesProductWithoutCategoryOrCodeAndPostsOpeningStockOnlyOnce()
    {
        using var fixture = new InventoryFixture();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.ProductName = "Item";
        vm.OpeningStock = 12.5m;
        vm.PurchasePrice = 15m;
        vm.SellingPrice = 20m;
        await vm.SaveProductCommand.ExecuteAsync(null);

        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.True(vm.IsEditing);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("ITEM-0001", vm.Sku);
        Assert.Equal(12.5m, vm.EditedProduct!.StockOnHand);
        Assert.Equal("General", vm.SelectedCategory!.Name);
        Assert.False(vm.CanEditBaseUnit);
        Assert.Single(vm.StockHistory);

        vm.ProductName = "Updated item";
        await vm.SaveProductCommand.ExecuteAsync(null);
        using var database = fixture.CreateDatabase();
        Assert.Equal("Updated item", (await database.Products.SingleAsync()).Name);
        Assert.Single(await database.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task CreatingAnItemRevealsItInTheListEvenWhenPreviousFiltersExcludedIt()
    {
        using var fixture = new InventoryFixture();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SearchText = "old search";
        vm.SelectedFilter = "Archived";
        vm.ProductName = "New item";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Empty(vm.SearchText);
        Assert.Equal("Active items", vm.SelectedFilter);
        Assert.Equal("New item", Assert.Single(vm.FilteredProducts).Name);
        Assert.Equal(vm.EditedProduct!.Id, vm.SelectedStockItem!.Id);
    }

    [Fact]
    public async Task FilteringAndRefreshingDoNotChangeTheProductBeingEditedOrEraseDrafts()
    {
        using var fixture = new InventoryFixture();
        var (first, _) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        vm.ProductName = "Changed name";
        vm.SearchText = "does not match";
        Assert.Empty(vm.FilteredProducts);
        Assert.Null(vm.SelectedStockItem);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Changed name", vm.ProductName);
        Assert.NotNull(vm.SelectedCategory);
        Assert.True(vm.HasUnsavedChanges);
        await vm.SaveProductCommand.ExecuteAsync(null);

        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        Assert.Equal(2, await database.Products.CountAsync());
        Assert.Equal("Changed name", (await database.Products.FindAsync(first.Id))!.Name);
    }

    [Fact]
    public async Task ChangingCategoryWhileEditingRebuildsFieldsAndSavesNewCategory()
    {
        using var fixture = new InventoryFixture();
        var (first, _) = await fixture.SeedAsync();
        using (var database = fixture.CreateDatabase())
        {
            database.ProductCategories.Add(new ProductCategory
            {
                Name = "Clothing",
                AttributeDefinitionsJson = JsonSerializer.Serialize(new[]
                {
                    new ProductAttributeDefinition("Size", "text", true, ["S", "M", "L"])
                })
            });
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        Assert.Equal("Brand", Assert.Single(vm.AttributeFields).Name);
        vm.SelectedCategory = vm.Categories.Single(category => category.Name == "Clothing");
        var size = Assert.Single(vm.AttributeFields);
        Assert.Equal("Size", size.Name);
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.Contains("required Size", vm.ErrorMessage);
        size.Value = "M";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal("M", Assert.Single(vm.AttributeFields).Value);
        Assert.False(vm.HasUnsavedChanges);
        using var saved = fixture.CreateDatabase();
        var product = await saved.Products.Include(item => item.Category).SingleAsync(item => item.Id == first.Id);
        Assert.Equal("Clothing", product.Category!.Name);
        Assert.Equal("M", JsonSerializer.Deserialize<Dictionary<string, string>>(product.AttributesJson)!["Size"]);
    }

    [Fact]
    public async Task CategorySaveKeepsDraftProductValuesAndAddsItsCustomFields()
    {
        using var fixture = new InventoryFixture();
        var vm = fixture.ViewModel;
        vm.ProductName = "Draft item";
        vm.CategoryEditorName = "Hardware";
        vm.CategoryEditorAttributes = "Brand\nSize!=S|M|L";
        await vm.SaveCategoryCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal("Draft item", vm.ProductName);
        Assert.Equal("Hardware", vm.SelectedCategory!.Name);
        Assert.Equal(2, vm.AttributeFields.Count);
        vm.AttributeFields.Single(field => field.Name == "Size").Value = "L";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal("Hardware", Assert.Single(vm.Products).CategoryName);

        vm.StartNewCategoryCommand.Execute(null);
        vm.CategoryEditorName = "Unfinished category";
        vm.StartNewCategoryCommand.Execute(null);
        Assert.Empty(vm.CategoryEditorName);
    }

    [Fact]
    public async Task UnsavedChangesRequireExplicitDiscardBeforeSwitchingProductsOrStartingNew()
    {
        using var fixture = new InventoryFixture();
        var (first, second) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        vm.ProductName = "Draft";
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == second.Id);
        Assert.True(vm.HasPendingNavigation);
        Assert.Equal(first.Id, vm.EditedProduct!.Id);
        Assert.Equal(first.Id, vm.SelectedStockItem!.Id);
        vm.CancelProductNavigationCommand.Execute(null);
        Assert.Equal("Draft", vm.ProductName);
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == second.Id);
        vm.DiscardProductChangesCommand.Execute(null);
        Assert.Equal(second.Id, vm.EditedProduct!.Id);
        Assert.False(vm.HasUnsavedChanges);
        vm.SellingPrice = 100;
        vm.StartNewProductCommand.Execute(null);
        Assert.True(vm.IsEditing);
        Assert.True(vm.HasPendingNavigation);
        vm.DiscardProductChangesCommand.Execute(null);
        Assert.True(vm.IsNewProduct);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Null(vm.EditedProduct);
    }

    [Fact]
    public async Task ArchiveRestoreAndFiltersShowTheExpectedStockRows()
    {
        using var fixture = new InventoryFixture();
        var (first, second) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        Assert.Equal(2, vm.TotalProductCount);
        Assert.Equal(1, vm.LowStockCount);
        Assert.Equal(1, vm.OutOfStockCount);
        vm.SelectedFilter = "Low stock";
        Assert.Equal(first.Id, Assert.Single(vm.FilteredProducts).Id);
        vm.SelectedFilter = "Out of stock";
        Assert.Equal(second.Id, Assert.Single(vm.FilteredProducts).Id);
        vm.SelectedFilter = "Active items";
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        await vm.SetProductActiveCommand.ExecuteAsync(vm.EditedProduct);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.False(vm.CanAdjustStock);
        Assert.Equal(second.Id, Assert.Single(vm.FilteredProducts).Id);
        vm.SelectedFilter = "All items";
        Assert.Equal(2, vm.FilteredProducts.Count);
        vm.SelectedFilter = "Archived";
        Assert.True(Assert.Single(vm.FilteredProducts).IsArchived);
        await vm.SetProductActiveCommand.ExecuteAsync(vm.EditedProduct);
        Assert.Empty(vm.FilteredProducts);
        Assert.True(vm.CanAdjustStock);
        Assert.Equal(2, vm.TotalProductCount);
        using var database = fixture.CreateDatabase();
        Assert.Single(await database.StockMovements.ToListAsync());
    }

    [Fact]
    public async Task AdjustmentPostsToSelectedItemAndRejectsNegativeBalances()
    {
        using var fixture = new InventoryFixture();
        var (first, _) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        vm.StockAdjustmentQuantity = -3;
        vm.StockAdjustmentNote = "Stock count";
        await vm.RecordStockAdjustmentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(2m, vm.EditedProduct!.StockOnHand);
        Assert.Equal(2, vm.StockHistory.Count);
        Assert.Equal("Stock count", vm.StockHistory[0].Note);
        vm.StockAdjustmentQuantity = -3;
        await vm.RecordStockAdjustmentCommand.ExecuteAsync(null);
        Assert.Contains("negative", vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        Assert.Equal(2, await database.StockMovements.CountAsync());
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task AdjustmentUsesLatestBalanceRatherThanTheCachedStock()
    {
        using var fixture = new InventoryFixture();
        var (first, _) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        using (var database = fixture.CreateDatabase())
        {
            database.StockMovements.Add(new StockMovement
            {
                ProductId = first.Id, Type = StockMovementType.Purchase, QuantityInBaseUnit = 10,
                BaseUnitCode = "each", Reference = "PURCHASE"
            });
            await database.SaveChangesAsync();
        }
        vm.StockAdjustmentQuantity = -10;
        await vm.RecordStockAdjustmentCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(5m, vm.EditedProduct!.StockOnHand);
    }

    [Fact]
    public async Task PreventsUnitChangesAfterTransactionsAndProtectsUnsavedChangesFromAdjustments()
    {
        using var fixture = new InventoryFixture();
        var (first, _) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        Assert.False(vm.CanEditBaseUnit);
        vm.BaseUnitCode = "kg";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.Contains("unit cannot be changed", vm.ErrorMessage);
        vm.StockAdjustmentQuantity = 2;
        await vm.RecordStockAdjustmentCommand.ExecuteAsync(null);
        Assert.Contains("Save or discard", vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        Assert.Equal("each", (await database.Products.FindAsync(first.Id))!.BaseUnitCode);
        Assert.Single(await database.StockMovements.ToListAsync());
    }

    [Theory]
    [InlineData("code")]
    [InlineData("barcode")]
    public async Task RejectsCaseInsensitiveDuplicateCodesAndBarcodes(string field)
    {
        using var fixture = new InventoryFixture();
        await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.ProductName = "New item";
        if (field == "code") vm.Sku = "item-a";
        else vm.Barcode = "abc123";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.Contains(field == "code" ? "SKU" : "barcode", vm.ErrorMessage);
        Assert.True(vm.IsNewProduct);
        using var database = fixture.CreateDatabase();
        Assert.Equal(2, await database.Products.CountAsync());
    }

    [Fact]
    public async Task GeneratedCodesSkipExistingCodesRegardlessOfCase()
    {
        using var fixture = new InventoryFixture();
        await fixture.SeedAsync();
        using (var database = fixture.CreateDatabase())
        {
            var first = await database.Products.FirstAsync();
            first.Sku = "item-0003";
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.ProductName = "New item";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal("ITEM-0004", vm.Sku);
    }

    [Fact]
    public async Task GeneralCategoryFieldsAppearOnNewProductsAndRefreshPreservesTheirValues()
    {
        using var fixture = new InventoryFixture();
        await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("General", vm.SelectedCategory!.Name);
        var brand = Assert.Single(vm.AttributeFields);
        brand.Value = "Local brand";
        vm.ProductName = "New item";
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Local brand", Assert.Single(vm.AttributeFields).Value);
        Assert.True(vm.HasUnsavedChanges);
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        using var database = fixture.CreateDatabase();
        var product = await database.Products.SingleAsync(item => item.Name == "New item");
        Assert.Contains("Local brand", product.AttributesJson);
    }

    [Fact]
    public async Task AdjustmentRejectsRemovalWhenAnotherTransactionHasConsumedTheStock()
    {
        using var fixture = new InventoryFixture();
        var (first, _) = await fixture.SeedAsync();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.Single(row => row.Id == first.Id);
        using (var database = fixture.CreateDatabase())
        {
            database.StockMovements.Add(new StockMovement
            {
                ProductId = first.Id, Type = StockMovementType.Sale, QuantityInBaseUnit = 5,
                BaseUnitCode = "each", Reference = "SALE"
            });
            await database.SaveChangesAsync();
        }
        vm.StockAdjustmentQuantity = -1;
        await vm.RecordStockAdjustmentCommand.ExecuteAsync(null);
        Assert.Contains("negative", vm.ErrorMessage);
        using var saved = fixture.CreateDatabase();
        Assert.Equal(2, await saved.StockMovements.CountAsync());
    }

    [Fact]
    public async Task ReadOnlyLicenseRejectsAllInventoryWrites()
    {
        using var fixture = new InventoryFixture();
        await fixture.SeedAsync();
        var vm = new ProductStockViewModel(fixture.CreateDatabase, () => false);
        await vm.LoadAsync();
        vm.SelectedStockItem = vm.Products.First();
        vm.ProductName = "Changed";
        await vm.SaveProductCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        vm.CategoryEditorName = "New category";
        await vm.SaveCategoryCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        await vm.SetProductActiveCommand.ExecuteAsync(vm.EditedProduct);
        Assert.True(vm.HasError);
        vm.StockAdjustmentQuantity = 2;
        await vm.RecordStockAdjustmentCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        using var database = fixture.CreateDatabase();
        Assert.DoesNotContain(await database.Products.ToListAsync(), item => item.Name == "Changed" || !item.IsActive);
        Assert.Single(await database.ProductCategories.ToListAsync());
        Assert.Single(await database.StockMovements.ToListAsync());
    }

    private sealed class InventoryFixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public ProductStockViewModel ViewModel { get; }

        public InventoryFixture()
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            ViewModel = new ProductStockViewModel(CreateDatabase, () => true);
        }

        public HisabProDbContext CreateDatabase() => new(options);

        public async Task<(Product First, Product Second)> SeedAsync()
        {
            using var database = CreateDatabase();
            var category = new ProductCategory
            {
                Name = "General",
                AttributeDefinitionsJson = JsonSerializer.Serialize(new[]
                {
                    new ProductAttributeDefinition("Brand", "text", false)
                })
            };
            var first = new Product
            {
                Name = "Item A", Sku = "ITEM-A", Barcode = "ABC123", BaseUnitCode = "each",
                Category = category, SellingPrice = 25, ReorderLevel = 5,
                AttributesJson = "{\"Brand\":\"Acme\"}"
            };
            var second = new Product
            {
                Name = "Item B", Sku = "ITEM-B", BaseUnitCode = "each", Category = category
            };
            database.Products.AddRange(first, second);
            database.StockMovements.Add(new StockMovement
            {
                Product = first, Type = StockMovementType.Opening, QuantityInBaseUnit = 5,
                BaseUnitCode = "each", Reference = "OPENING-A"
            });
            await database.SaveChangesAsync();
            return (first, second);
        }

        public void Dispose() => connection.Dispose();
    }
}
