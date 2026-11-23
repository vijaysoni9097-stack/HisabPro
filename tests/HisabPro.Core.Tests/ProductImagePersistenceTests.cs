using HisabPro.Core.Inventory;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ProductImagePersistenceTests
{
    [Fact]
    public async Task UpgradesExistingProductsAndIncludesImagesInDatabaseBackups()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"hisabpro-images-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "working.db");
            var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
            await using (var database = new HisabProDbContext(options))
            {
                await database.GetService<IMigrator>().MigrateAsync("20261106094650_CustomerPaymentsAndAdvances");
                database.Products.Add(new Product
                {
                    Name = "Existing item", Sku = "OLD", BaseUnitCode = "each",
                    Category = new ProductCategory { Name = "General" }
                });
                await database.SaveChangesAsync();
                await database.Database.MigrateAsync();
                var product = await database.Products.SingleAsync();
                Assert.Equal("Existing item", product.Name);
                Assert.Empty(await database.ProductImages.ToListAsync());
                database.ProductImages.Add(new ProductImage { ProductId = product.Id, Data = [1, 2, 3] });
                await database.SaveChangesAsync();
            }
            var backup = await BackupAndCsvMigration.CreateBackupFromDatabaseAsync(path, Path.Combine(directory, "backups"), 2);
            var copiedOptions = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={backup};Pooling=False").Options;
            await using var copied = new HisabProDbContext(copiedOptions);
            Assert.Equal("Existing item", (await copied.Products.SingleAsync()).Name);
            Assert.Equal(new byte[] { 1, 2, 3 }, (await copied.ProductImages.SingleAsync()).Data);
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class Direct(HostedDatabase host) : IRemoteDatabase
    {
        private readonly Guid peer = Guid.NewGuid();
        public Task<DatabaseResult> ExecuteAsync(DatabaseRequest request, CancellationToken token = default) =>
            host.ExecuteAsync(peer, request, token);
    }

    [Fact]
    public async Task PairedDeviceCanSaveReopenAndRemoveAnImageThroughTheProductForm()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hisabpro-image-sync-{Guid.NewGuid():N}.db");
        var local = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
        HisabProDbContext CreateLocal() => new(local);
        try
        {
            await using (var setup = CreateLocal()) await setup.Database.MigrateAsync();
            await using var host = new HostedDatabase(CreateLocal);
            await using var connection = new RemoteDatabaseConnection(new Direct(host), host.SchemaId);
            var remote = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            var vm = new ProductStockViewModel(() => new HisabProDbContext(remote), () => true);
            var image = new byte[ProductImageViewModel.MaxStoredBytes];
            new Random(42).NextBytes(image);
            vm.ProductName = "Paired item";
            vm.ProductImage.SetImage(image);
            await vm.SaveProductCommand.ExecuteAsync(null);
            Assert.False(vm.HasError, vm.ErrorMessage);
            Assert.Equal(image, vm.ProductImage.Data);
            await using (var check = CreateLocal())
                Assert.Equal(image, (await check.ProductImages.SingleAsync()).Data);
            vm.ProductImage.RemoveImageCommand.Execute(null);
            await vm.SaveProductCommand.ExecuteAsync(null);
            Assert.False(vm.HasError, vm.ErrorMessage);
            await using var final = CreateLocal();
            Assert.Empty(await final.ProductImages.ToListAsync());
        }
        finally { File.Delete(path); }
    }
}
