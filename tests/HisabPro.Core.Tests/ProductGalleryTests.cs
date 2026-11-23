using HisabPro.Core.Business;
using HisabPro.Core.Inventory;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Sync;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ProductGalleryTests
{
    // Exercise the actual response-size and encrypted-frame limits used by devices.
    private sealed class EncryptedDatabase(HostedDatabase host) : IRemoteDatabase
    {
        private readonly Guid peer = Guid.NewGuid();
        private readonly Guid server = Guid.NewGuid();
        private readonly EncryptedFrames encryption = new(PairingInvitation.Create("ws://localhost/relay"));
        public async Task<DatabaseResult> ExecuteAsync(DatabaseRequest request, CancellationToken token = default)
        {
            var rpc = new RpcMessage(Guid.NewGuid(), false, "database/1", JsonSerializer.Serialize(request));
            var incoming = encryption.Open<RpcMessage>(encryption.Seal(peer, server, rpc));
            var response = await host.HandleAsync(peer, incoming);
            var reply = encryption.Open<RpcMessage>(encryption.Seal(server, peer, incoming with { Reply = true, Body = response }));
            return JsonSerializer.Deserialize<DatabaseResult>(reply.Body)!;
        }
    }

    [Fact]
    public async Task PairedGalleryLoadsMaximumSizePhotosAcrossPagesAndRefreshesHostChanges()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hisabpro-gallery-sync-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
        HisabProDbContext CreateLocal() => new(options);
        try
        {
            var image = new byte[ProductImageViewModel.MaxStoredBytes];
            new Random(42).NextBytes(image);
            await using (var db = CreateLocal())
            {
                await db.Database.MigrateAsync();
                var category = new ProductCategory { Name = "Shared collection" };
                for (var i = 0; i < 26; i++)
                {
                    var product = new Product { Name = $"Product {i:00}", Sku = $"P{i:00}", BaseUnitCode = "each", Category = category,
                        Description = new string('A', 2000), SellingPrice = 100 + i };
                    db.Products.Add(product);
                    db.ProductImages.Add(new ProductImage { Product = product, Data = image });
                    db.StockMovements.Add(Move(product, StockMovementType.Opening, 5));
                }
                await db.SaveChangesAsync();
            }
            await using var host = new HostedDatabase(CreateLocal);
            var transport = new EncryptedDatabase(host);
            HisabProDbContext CreateRemote() => new(new DbContextOptionsBuilder<HisabProDbContext>()
                .UseSqlite(new RemoteDatabaseConnection(transport, host.SchemaId), contextOwnsConnection: true).Options);
            var vm = new ProductGalleryViewModel(CreateRemote);
            await vm.LoadAsync();
            Assert.False(vm.HasError, vm.ErrorMessage);
            Assert.Equal(24, vm.VisibleProducts.Count);
            Assert.All(vm.VisibleProducts, p => { Assert.Equal(image, p.ImageData); Assert.True(p.InStock); });
            vm.NextPageCommand.Execute(null);
            await vm.ImageLoadTask;
            Assert.False(vm.HasError, vm.ErrorMessage);
            Assert.Equal(2, vm.VisibleProducts.Count);
            Assert.All(vm.VisibleProducts, p => Assert.Equal(image, p.ImageData));
            await using (var db = CreateLocal())
            {
                var product = await db.Products.SingleAsync(p => p.Sku == "P00");
                product.Name = "Updated by desktop";
                product.SellingPrice = 999;
                (await db.ProductImages.SingleAsync(p => p.ProductId == product.Id)).Data = [4, 5, 6];
                db.StockMovements.Add(Move(product, StockMovementType.Sale, 5));
                await db.SaveChangesAsync();
            }
            vm.SearchText = "Updated by desktop";
            await vm.ImageLoadTask;
            await vm.LoadAsync();
            Assert.False(vm.HasError, vm.ErrorMessage);
            var updated = Assert.Single(vm.VisibleProducts);
            Assert.Equal(999, updated.SellingPrice);
            Assert.False(updated.InStock);
            Assert.Equal(new byte[] { 4, 5, 6 }, updated.ImageData);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task LoadsActiveCatalogWithBusinessBrandingAndOnlyCustomerInformation()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync();
        await fixture.Model.LoadAsync();
        var vm = fixture.Model;
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal("The Shop", vm.BusinessName);
        Assert.Equal(3, vm.VisibleProducts.Count);
        Assert.DoesNotContain(vm.VisibleProducts, p => p.Sku == "ARCHIVED");
        var item = vm.VisibleProducts.Single(p => p.Sku == "LAMP");
        Assert.Equal("Lighting", item.Category);
        Assert.Equal("Finish: Brass · Size: M", item.Attributes);
        Assert.Equal("₹1,200.00", item.Price);
        Assert.Equal("per each", item.PriceUnit);
        Assert.True(item.InStock);
        Assert.Equal(new byte[] { 1, 2, 3 }, item.ImageData);
        Assert.DoesNotContain(typeof(GalleryProduct).GetProperties(), p =>
            p.Name.Contains("Purchase") || p.Name.Contains("Supplier") || p.Name.Contains("Quantity"));
    }

    [Fact]
    public async Task CombinesCaseInsensitiveSearchCategoryAvailabilityAndPhotoFilters()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync();
        await fixture.Model.LoadAsync();
        var vm = fixture.Model;
        vm.SelectedCategory = vm.Categories.Single(c => c.Name == "Lighting");
        vm.SearchText = "  brASS  ";
        vm.InStockOnly = true;
        vm.PhotosOnly = true;
        await vm.ImageLoadTask;
        Assert.Equal("LAMP", Assert.Single(vm.VisibleProducts).Sku);
        vm.SearchText = "no match";
        Assert.True(vm.IsEmpty);
        vm.ClearFiltersCommand.Execute(null);
        await vm.ImageLoadTask;
        Assert.Equal(3, vm.VisibleProducts.Count);
        Assert.False(vm.InStockOnly);
        Assert.False(vm.PhotosOnly);
        vm.SearchText = "vase";
        Assert.Equal("VASE", Assert.Single(vm.VisibleProducts).Sku);
    }

    [Fact]
    public async Task ComputesAvailabilityFromEveryLedgerSignRuleAndHandlesNoPriceAndMalformedAttributes()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync();
        using (var db = fixture.CreateDatabase())
        {
            var product = await db.Products.SingleAsync(p => p.Sku == "LAMP");
            db.StockMovements.AddRange(
                Move(product, StockMovementType.Purchase, -3),
                Move(product, StockMovementType.Sale, -4),
                Move(product, StockMovementType.SalesReturn, -2),
                Move(product, StockMovementType.PurchaseReturn, -1),
                Move(product, StockMovementType.TransferIn, -1),
                Move(product, StockMovementType.TransferOut, 1),
                Move(product, StockMovementType.Damage, -1),
                Move(product, StockMovementType.Adjustment, -1));
            await db.SaveChangesAsync();
        }
        await fixture.Model.LoadAsync();
        Assert.False(fixture.Model.HasError, fixture.Model.ErrorMessage);
        Assert.False(fixture.Model.VisibleProducts.Single(p => p.Sku == "LAMP").InStock);
        var unpriced = fixture.Model.VisibleProducts.Single(p => p.Sku == "SHADE");
        Assert.Equal("Ask for price", unpriced.Price);
        Assert.Empty(unpriced.PriceUnit);
        Assert.Empty(unpriced.Attributes);
        Assert.Equal("Currently unavailable", unpriced.Availability);
    }

    [Fact]
    public async Task SortsPricesWithUnpricedItemsLastAndRefreshPreservesFilters()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync();
        var vm = fixture.Model;
        await vm.LoadAsync();
        vm.SelectedSort = "Price: high to low";
        await vm.ImageLoadTask;
        Assert.Equal(new[] { "LAMP", "VASE", "SHADE" }, vm.VisibleProducts.Select(p => p.Sku));
        vm.SelectedSort = "Price: low to high";
        await vm.ImageLoadTask;
        Assert.Equal(new[] { "VASE", "LAMP", "SHADE" }, vm.VisibleProducts.Select(p => p.Sku));
        vm.SelectedCategory = vm.Categories.Single(c => c.Name == "Lighting");
        vm.PhotosOnly = true;
        vm.ShowPrices = false;
        await vm.ImageLoadTask;
        await vm.LoadAsync();
        Assert.Equal("LAMP", Assert.Single(vm.VisibleProducts).Sku);
        Assert.Equal("Lighting", vm.SelectedCategory?.Name);
        Assert.False(vm.ShowPrices);
        Assert.True(vm.PhotosOnly);
    }

    [Fact]
    public async Task BoundsPhotoMemoryAndNavigatesDetailAcrossPages()
    {
        using var fixture = new Fixture();
        using (var db = fixture.CreateDatabase())
        {
            var category = new ProductCategory { Name = "Collection" };
            for (var i = 0; i < 27; i++)
            {
                var product = new Product { Name = $"Product {i:00}", Sku = $"P{i:00}", BaseUnitCode = "each", Category = category };
                db.Products.Add(product);
                db.ProductImages.Add(new ProductImage { Product = product, Data = [1, 2, 3] });
            }
            await db.SaveChangesAsync();
        }
        var vm = fixture.Model;
        await vm.LoadAsync();
        Assert.False(vm.HasError, vm.ErrorMessage);
        var firstPage = vm.VisibleProducts.ToList();
        Assert.Equal(24, firstPage.Count);
        Assert.All(firstPage, p => Assert.NotNull(p.ImageData));
        vm.OpenProductCommand.Execute(firstPage.Last());
        Assert.Equal("24 of 27", vm.SelectionPosition);
        vm.NextProductCommand.Execute(null);
        await vm.ImageLoadTask;
        Assert.Equal("25 of 27", vm.SelectionPosition);
        Assert.Equal("Page 2 of 2", vm.PageLabel);
        Assert.Equal(3, vm.VisibleProducts.Count);
        Assert.All(firstPage, p => Assert.Null(p.ImageData));
        vm.PreviousProductCommand.Execute(null);
        await vm.ImageLoadTask;
        Assert.Equal("24 of 27", vm.SelectionPosition);
        Assert.Equal("Page 1 of 2", vm.PageLabel);
        vm.CloseProductCommand.Execute(null);
        vm.NextPageCommand.Execute(null);
        await vm.ImageLoadTask;
        Assert.False(vm.CanNextPage);
        vm.PreviousPageCommand.Execute(null);
        await vm.ImageLoadTask;
        Assert.False(vm.CanPreviousPage);
    }

    [Fact]
    public async Task ShowcaseEscapeClosesDetailFirstAndNeverPostsBusinessRecords()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync();
        var vm = fixture.Model;
        await vm.LoadAsync();
        vm.StartShowcaseCommand.Execute(null);
        vm.ShowPrices = false;
        vm.OpenProductCommand.Execute(vm.VisibleProducts[0]);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.HasSelection);
        Assert.True(vm.IsShowcase);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsShowcase);
        Assert.False(vm.ShowPrices);
        using var db = fixture.CreateDatabase();
        Assert.Equal(4, await db.Products.CountAsync());
        Assert.Single(await db.StockMovements.ToListAsync());
        Assert.Empty(await db.SalesInvoices.ToListAsync());
        Assert.Empty(await db.PurchaseInvoices.ToListAsync());
    }

    [Fact]
    public async Task EmptyCatalogAndStorageErrorsHaveUsefulStates()
    {
        using var fixture = new Fixture();
        await fixture.Model.LoadAsync();
        Assert.True(fixture.Model.IsEmpty);
        Assert.Equal("Your collection starts here", fixture.Model.EmptyTitle);
        var failing = new ProductGalleryViewModel(() => throw new IOException("private storage details"));
        await failing.LoadAsync();
        Assert.True(failing.HasError);
        Assert.False(failing.IsBusy);
        Assert.DoesNotContain("private storage details", failing.ErrorMessage);
    }

    private static StockMovement Move(Product product, StockMovementType type, decimal quantity) => new()
    { Product = product, Type = type, QuantityInBaseUnit = quantity, BaseUnitCode = "each", Reference = "TEST" };

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        private readonly DbContextOptions<HisabProDbContext> options;
        public ProductGalleryViewModel Model { get; }
        public Fixture()
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var db = CreateDatabase();
            db.Database.Migrate();
            Model = new(CreateDatabase);
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public async Task SeedAsync()
        {
            using var db = CreateDatabase();
            var lighting = new ProductCategory { Name = "Lighting" };
            var decor = new ProductCategory { Name = "Decor" };
            var lamp = new Product { Name = "Brass lamp", Sku = "LAMP", Category = lighting, BaseUnitCode = "each",
                SellingPrice = 1200, PurchasePrice = 700, Description = "Warm light for your home.",
                AttributesJson = "{\"Finish\":\"Brass\",\"Size\":\"M\"}" };
            db.Products.AddRange(lamp,
                new Product { Name = "Linen shade", Sku = "SHADE", Category = lighting, BaseUnitCode = "each", AttributesJson = "broken json" },
                new Product { Name = "Ceramic vase", Sku = "VASE", Category = decor, BaseUnitCode = "each", SellingPrice = 400 },
                new Product { Name = "Archived item", Sku = "ARCHIVED", Category = decor, BaseUnitCode = "each", IsActive = false });
            db.BusinessConfigurations.Add(new BusinessConfiguration { Id = 1, BusinessName = "Registered Shop", TradeName = "The Shop" });
            db.ProductImages.Add(new ProductImage { Product = lamp, Data = [1, 2, 3] });
            db.StockMovements.Add(Move(lamp, StockMovementType.Opening, -2));
            await db.SaveChangesAsync();
        }
        public void Dispose() => connection.Dispose();
    }
}
