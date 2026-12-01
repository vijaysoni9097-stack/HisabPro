using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class BackupAndCsvMigrationTests
{
    [Fact]
    public void ParseCsvSupportsEscapedQuotesCommasAndNewlines()
    {
        const string csv = "name,note\r\n\"Blue, large\",\"Says \"\"hello\"\"\nand goodbye\"\r\n";

        var error = BackupAndCsvMigration.ParseCsv(csv, out var records);

        Assert.Empty(error);
        Assert.Equal(2, records.Count);
        Assert.Equal("Blue, large", records[1][0]);
        Assert.Equal("Says \"hello\"\nand goodbye", records[1][1]);
    }

    [Fact]
    public async Task BackupCreatesASeparateConsistentDatabaseCopy()
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), $"hisabpro-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var sourcePath = Path.Combine(temporaryDirectory, "working.db");
            var backupDirectory = Path.Combine(temporaryDirectory, "backups");
            await using (var connection = new SqliteConnection($"Data Source={sourcePath};Pooling=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE Sample (Value TEXT NOT NULL); INSERT INTO Sample VALUES ('saved');";
                await command.ExecuteNonQueryAsync();
            }

            var backupPath = await BackupAndCsvMigration.CreateBackupFromDatabaseAsync(
                sourcePath, backupDirectory, retentionCount: 2);

            Assert.NotEqual(Path.GetFullPath(sourcePath), Path.GetFullPath(backupPath));
            await using var backupConnection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await backupConnection.OpenAsync();
            await using var verify = backupConnection.CreateCommand();
            verify.CommandText = "SELECT Value FROM Sample;";
            Assert.Equal("saved", await verify.ExecuteScalarAsync());
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    [Fact]
    public void CsvTemplatesAreGeneratedWithExpectedMigrationFiles()
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), $"hisabpro-templates-{Guid.NewGuid():N}");
        var moduleDirectory = Path.Combine(temporaryDirectory, "products-module");
        try
        {
            BackupAndCsvMigration.WriteCsvTemplates(temporaryDirectory);
            BackupAndCsvMigration.WriteCsvTemplates(moduleDirectory, CsvImportModule.ProductsAndStock);

            Assert.Contains("products.csv", Directory.GetFiles(temporaryDirectory).Select(Path.GetFileName));
            Assert.Contains("sales_invoice_lines.csv", Directory.GetFiles(temporaryDirectory).Select(Path.GetFileName));
            Assert.Contains("purchase_invoice_lines.csv", Directory.GetFiles(temporaryDirectory).Select(Path.GetFileName));
            Assert.Contains("sku", File.ReadAllText(Path.Combine(temporaryDirectory, "products.csv")));
            Assert.Equal(3, Directory.GetFiles(moduleDirectory).Length);
            Assert.DoesNotContain("customers.csv",
                Directory.GetFiles(moduleDirectory).Select(Path.GetFileName));
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void OwnerCredentialsAreStoredAsSaltedHashes()
    {
        var credentialsPath = Path.Combine(Path.GetTempPath(), $"hisabpro-owner-{Guid.NewGuid():N}.json");
        try
        {
            LocalOwnerCredentialStore.Save("owner", "a-strong-password", credentialsPath);

            var storedCredentials = File.ReadAllText(credentialsPath);
            Assert.DoesNotContain("a-strong-password", storedCredentials, StringComparison.Ordinal);
            Assert.True(LocalOwnerCredentialStore.Verify("owner", "a-strong-password", credentialsPath));
            Assert.False(LocalOwnerCredentialStore.Verify("owner", "wrong-password", credentialsPath));
            Assert.False(LocalOwnerCredentialStore.Verify("other", "a-strong-password", credentialsPath));
        }
        finally
        {
            if (File.Exists(credentialsPath))
            {
                File.Delete(credentialsPath);
            }
        }
    }

    [Fact]
    public void SignedLicenseRejectsTamperingAndEnforcesItsExpiry()
    {
        using var rsa = RSA.Create(3072);
        var issuedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var payload = new LicensePayload(
            "license",
            Guid.NewGuid().ToString("N"),
            "Sample Shop",
            Guid.NewGuid().ToString("N"),
            issuedAt,
            new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        var signedLicense = LicenseService.Sign(payload, rsa.ExportPkcs8PrivateKeyPem());
        var licenseJson = LicenseService.Serialize(signedLicense);
        var publicKey = rsa.ExportSubjectPublicKeyInfoPem();

        var valid = LicenseService.Validate(licenseJson, payload.InstallationId,
            new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), publicKey);
        var expired = LicenseService.Validate(licenseJson, payload.InstallationId,
            new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), publicKey);
        var wrongInstallation = LicenseService.Validate(licenseJson, Guid.NewGuid().ToString("N"),
            issuedAt, publicKey);
        var tampered = LicenseService.Serialize(signedLicense with
        {
            Payload = payload with { CustomerName = "Other Shop" }
        });
        var invalidSignature = LicenseService.Validate(tampered, payload.InstallationId,
            issuedAt, publicKey);

        Assert.True(valid.IsSignatureValid);
        Assert.False(valid.IsExpired);
        Assert.True(expired.IsReadOnly);
        Assert.False(wrongInstallation.IsSignatureValid);
        Assert.False(invalidSignature.IsSignatureValid);
    }

    [Fact]
    public void LicenseRuntimeStopsWritesAtExpiryWhileAppIsStillOpen()
    {
        try
        {
            LicenseRuntime.SetLicense(true, DateTime.UtcNow.AddSeconds(-1));
            Assert.False(LicenseRuntime.CanWrite);

            LicenseRuntime.SetLicense(true, DateTime.UtcNow.AddMinutes(1));
            Assert.True(LicenseRuntime.CanWrite);
        }
        finally
        {
            LicenseRuntime.SetLicense(true, null);
        }
    }

    [Fact]
    public async Task ImportCsvDirectoryImportsOpeningStockAndInvoiceHistoryAtomically()
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), $"hisabpro-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            WriteCsv(temporaryDirectory, "categories.csv", "name,description,attributeDefinitionsJson\nGrains,Food,[]\n");
            WriteCsv(temporaryDirectory, "products.csv",
                "categoryName,name,sku,barcode,description,baseUnitCode,attributesJson,hsnSac,gstRatePercent,purchasePrice,sellingPrice,reorderLevel,isActive\n" +
                "Grains,Wheat,WH-01,,,kg,{},,5,20,30,2,true\n");
            WriteCsv(temporaryDirectory, "opening_stock.csv",
                "sku,quantity,unitCode,occurredAtUtc,notes\nWH-01,12,kg,2026-04-01T00:00:00Z,Migration opening balance\n");
            WriteCsv(temporaryDirectory, "sales_invoices.csv",
                "invoiceNumber,issuedAtUtc,customerName,customerGstin,sellerStateCode,placeOfSupplyStateCode,pricesIncludeGst,taxableAmount,discountAmount,cgstAmount,sgstAmount,igstAmount,grandTotal,amountPaid,paymentMode\n" +
                "HP-1,2026-04-02T00:00:00Z,Walk-in,,01,01,false,100,0,2.5,2.5,0,105,5,Cash\n");
            WriteCsv(temporaryDirectory, "sales_invoice_lines.csv",
                "invoiceNumber,sku,itemName,unitCode,hsnSac,quantity,unitPrice,discountPercent,gstRatePercent,taxableAmount,cgstAmount,sgstAmount,igstAmount,lineTotal\n" +
                "HP-1,WH-01,Wheat,kg,,2,50,0,5,100,2.5,2.5,0,105\n");
            WriteCsv(temporaryDirectory, "purchase_invoices.csv",
                "purchaseNumber,supplierName,supplierInvoiceNumber,supplierGstin,sellerStateCode,supplierStateCode,pricesIncludeGst,purchasedAtUtc,taxableAmount,discountAmount,cgstAmount,sgstAmount,igstAmount,additionalCharges,grandTotal,amountPaid,paymentMode\n" +
                "PUR-1,Grain supplier,,,01,01,false,2026-04-03T00:00:00Z,200,0,5,5,0,0,210,0,Other\n");
            WriteCsv(temporaryDirectory, "purchase_invoice_lines.csv",
                "purchaseNumber,sku,itemName,unitCode,hsnSac,quantity,unitPrice,discountPercent,gstRatePercent,taxableAmount,cgstAmount,sgstAmount,igstAmount,lineTotal\n" +
                "PUR-1,WH-01,Wheat,kg,,10,20,0,5,200,5,5,0,210\n");

            var databasePath = Path.Combine(temporaryDirectory, "test.db");
            var options = new DbContextOptionsBuilder<HisabProDbContext>()
                .UseSqlite($"Data Source={databasePath};Pooling=False")
                .Options;
            await using (var setup = new HisabProDbContext(options))
            {
                await setup.Database.EnsureCreatedAsync();
            }

            var result = await BackupAndCsvMigration.ImportCsvDirectoryAsync(temporaryDirectory, options);

            Assert.Equal(1, result.Categories);
            Assert.Equal(1, result.Products);
            Assert.Equal(1, result.OpeningBalances);
            Assert.Equal(1, result.SalesInvoices);
            Assert.Equal(1, result.PurchaseInvoices);
            await using var database = new HisabProDbContext(options);
            Assert.Equal(1, await database.SalesInvoiceLines.CountAsync());
            Assert.Equal(1, await database.PurchaseInvoiceLines.CountAsync());
            var movement = await database.StockMovements.SingleAsync();
            Assert.Equal(12m, movement.QuantityInBaseUnit);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportCsvModulesCanBeImportedSequentially()
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), $"hisabpro-modules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            WriteCsv(temporaryDirectory, "categories.csv", "name,description,attributeDefinitionsJson\nGeneral,,[]\n");
            WriteCsv(temporaryDirectory, "products.csv",
                "categoryName,name,sku,baseUnitCode\nGeneral,Widget,W-1,ea\n");
            WriteCsv(temporaryDirectory, "opening_stock.csv",
                "sku,quantity,unitCode\nW-1,5,ea\n");
            WriteCsv(temporaryDirectory, "customers.csv",
                "name,phoneNumber,isActive\nSample Customer,1234567890,true\n");
            WriteCsv(temporaryDirectory, "suppliers.csv",
                "firmName,phoneNumber,isActive\nSample Supplier,1234567890,true\n");
            WriteCsv(temporaryDirectory, "sales_invoices.csv",
                "invoiceNumber,issuedAtUtc,customerName,sellerStateCode,placeOfSupplyStateCode,grandTotal,paymentMode\n" +
                "SALE-1,2026-04-02,Sample Customer,01,01,10,Cash\n");
            WriteCsv(temporaryDirectory, "sales_invoice_lines.csv",
                "invoiceNumber,sku,itemName,unitCode,quantity,unitPrice,lineTotal\n" +
                "SALE-1,W-1,Widget,ea,1,10,10\n");
            WriteCsv(temporaryDirectory, "purchase_invoices.csv",
                "purchaseNumber,supplierName,sellerStateCode,supplierStateCode,purchasedAtUtc,grandTotal,paymentMode\n" +
                "PUR-1,Sample Supplier,01,01,2026-04-03,5,Cash\n");
            WriteCsv(temporaryDirectory, "purchase_invoice_lines.csv",
                "purchaseNumber,sku,itemName,unitCode,quantity,unitPrice,lineTotal\n" +
                "PUR-1,W-1,Widget,ea,1,5,5\n");

            var options = new DbContextOptionsBuilder<HisabProDbContext>()
                .UseSqlite($"Data Source={Path.Combine(temporaryDirectory, "test.db")};Pooling=False")
                .Options;
            await using (var setup = new HisabProDbContext(options))
            {
                await setup.Database.EnsureCreatedAsync();
            }

            var stock = await BackupAndCsvMigration.ImportCsvModuleAsync(
                temporaryDirectory, CsvImportModule.ProductsAndStock, options);
            var parties = await BackupAndCsvMigration.ImportCsvModuleAsync(
                temporaryDirectory, CsvImportModule.CustomersAndSuppliers, options);
            var sales = await BackupAndCsvMigration.ImportCsvModuleAsync(
                temporaryDirectory, CsvImportModule.SalesAndBilling, options);
            var purchases = await BackupAndCsvMigration.ImportCsvModuleAsync(
                temporaryDirectory, CsvImportModule.Purchases, options);

            Assert.Equal(1, stock.Products);
            Assert.Equal(1, stock.OpeningBalances);
            Assert.Equal(1, parties.Customers);
            Assert.Equal(1, parties.Suppliers);
            Assert.Equal(1, sales.SalesInvoices);
            Assert.Equal(1, purchases.PurchaseInvoices);
            await using var database = new HisabProDbContext(options);
            Assert.Equal(1, await database.SalesInvoiceLines.CountAsync());
            Assert.Equal(1, await database.PurchaseInvoiceLines.CountAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                BackupAndCsvMigration.ImportCsvModuleAsync(
                    temporaryDirectory, CsvImportModule.ProductsAndStock, options));
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportCsvDirectoryRollsBackWhenALineReferencesUnknownProduct()
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), $"hisabpro-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            WriteCsv(temporaryDirectory, "products.csv",
                "categoryName,name,sku,baseUnitCode\nGeneral,Widget,W-1,ea\n");
            WriteCsv(temporaryDirectory, "sales_invoices.csv",
                "invoiceNumber,issuedAtUtc,customerName,sellerStateCode,placeOfSupplyStateCode,grandTotal,paymentMode\n" +
                "HP-1,2026-04-02,Walk-in,01,01,0,Cash\n");
            WriteCsv(temporaryDirectory, "sales_invoice_lines.csv",
                "invoiceNumber,sku,itemName,unitCode,quantity,unitPrice,lineTotal\n" +
                "HP-1,UNKNOWN,Widget,ea,1,1,1\n");

            var options = new DbContextOptionsBuilder<HisabProDbContext>()
                .UseSqlite($"Data Source={Path.Combine(temporaryDirectory, "test.db")};Pooling=False")
                .Options;
            await using (var setup = new HisabProDbContext(options))
            {
                await setup.Database.EnsureCreatedAsync();
            }

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                BackupAndCsvMigration.ImportCsvDirectoryAsync(temporaryDirectory, options));

            await using var database = new HisabProDbContext(options);
            Assert.Empty(await database.Products.ToListAsync());
            Assert.Empty(await database.SalesInvoices.ToListAsync());
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static void WriteCsv(string directory, string fileName, string contents) =>
        File.WriteAllText(Path.Combine(directory, fileName), contents);
}
