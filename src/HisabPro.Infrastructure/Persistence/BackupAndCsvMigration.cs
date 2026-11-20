using System.Globalization;
using HisabPro.Core.Business;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Infrastructure.Persistence;

public sealed record CsvImportResult(int Categories, int Products, int Customers, int Suppliers,
    int OpeningBalances, int SalesInvoices, int PurchaseInvoices);

public enum CsvImportModule
{
    ProductsAndStock,
    CustomersAndSuppliers,
    SalesAndBilling,
    Purchases
}

public static class BackupAndCsvMigration
{
    private const string BackupPrefix = "HisabPro-backup-";

    private static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>
    {
        ["categories.csv"] = "name,description,attributeDefinitionsJson",
        ["products.csv"] = "categoryName,name,sku,barcode,description,baseUnitCode,attributesJson,hsnSac,gstRatePercent,purchasePrice,sellingPrice,reorderLevel,isActive",
        ["customers.csv"] = "name,contactPerson,gstin,phoneNumber,alternatePhoneNumber,emailAddress,addressLine1,addressLine2,city,state,stateCode,postalCode,creditLimit,notes,isActive",
        ["suppliers.csv"] = "firmName,ownerName,gstin,phoneNumber,alternatePhoneNumber,emailAddress,addressLine1,addressLine2,city,state,stateCode,postalCode,notes,isActive",
        ["opening_stock.csv"] = "sku,quantity,unitCode,occurredAtUtc,notes",
        ["sales_invoices.csv"] = "invoiceNumber,issuedAtUtc,customerName,customerGstin,sellerStateCode,placeOfSupplyStateCode,pricesIncludeGst,taxableAmount,discountAmount,cgstAmount,sgstAmount,igstAmount,grandTotal,amountPaid,paymentMode,customerPhoneNumber",
        ["sales_invoice_lines.csv"] = "invoiceNumber,sku,itemName,unitCode,hsnSac,quantity,unitPrice,discountPercent,gstRatePercent,taxableAmount,cgstAmount,sgstAmount,igstAmount,lineTotal",
        ["purchase_invoices.csv"] = "purchaseNumber,supplierName,supplierInvoiceNumber,supplierGstin,sellerStateCode,supplierStateCode,pricesIncludeGst,purchasedAtUtc,taxableAmount,discountAmount,cgstAmount,sgstAmount,igstAmount,additionalCharges,grandTotal,amountPaid,paymentMode",
        ["purchase_invoice_lines.csv"] = "purchaseNumber,sku,itemName,unitCode,hsnSac,quantity,unitPrice,discountPercent,gstRatePercent,taxableAmount,cgstAmount,sgstAmount,igstAmount,lineTotal"
    };

    public static async Task<string> CreateBackupAsync(string destinationDirectory, int retentionCount,
        CancellationToken cancellationToken = default)
        => await CreateBackupFromDatabaseAsync(LocalDatabase.GetDatabasePath(), destinationDirectory,
            retentionCount, cancellationToken);

    public static async Task<string> CreateBackupFromDatabaseAsync(string sourcePath,
        string destinationDirectory, int retentionCount, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new ArgumentException("Choose a backup folder first.", nameof(destinationDirectory));
        }

        var sourceDirectory = Path.GetFullPath(Path.GetDirectoryName(sourcePath) ??
            throw new InvalidOperationException("The database source path has no parent directory."));
        var backupDirectory = Path.GetFullPath(destinationDirectory);
        if (sourceDirectory.Equals(backupDirectory,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a backup folder different from the database folder.");
        }

        Directory.CreateDirectory(destinationDirectory);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The HisabPro database does not exist yet.", sourcePath);
        }

        var backupPath = Path.Combine(destinationDirectory,
            $"{BackupPrefix}{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        await CopyDatabaseAsync(sourcePath, backupPath, cancellationToken);
        PruneBackups(destinationDirectory, retentionCount, backupPath);
        return backupPath;
    }

    public static async Task<string> RestoreBackupAsync(string backupPath, string destinationDirectory,
        int retentionCount, CancellationToken cancellationToken = default)
    {
        if (HisabPro.Infrastructure.Sync.DeviceSyncService.Current.IsConfigured)
            throw new InvalidOperationException("Disconnect device syncing before restoring a backup, then reopen HisabPro. This prevents changing the database while another device is using it.");
        if (!File.Exists(backupPath))
        {
            throw new FileNotFoundException("The selected backup file could not be found.", backupPath);
        }

        var currentDatabasePath = LocalDatabase.GetDatabasePath();
        if (Path.GetFullPath(backupPath).Equals(Path.GetFullPath(currentDatabasePath),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a backup file, not the active database file.");
        }

        await ValidateBackupAsync(backupPath, cancellationToken);
        string? safetyBackupPath = null;
        if (File.Exists(currentDatabasePath))
        {
            safetyBackupPath = await CreateSafetyBackupAsync(destinationDirectory, retentionCount,
                backupPath, cancellationToken);
        }

        await CopyDatabaseAsync(backupPath, currentDatabasePath, cancellationToken);
        await using var validationDatabase = new HisabProDbContext(LocalDatabase.CreateOptions());
        await validationDatabase.Database.MigrateAsync(cancellationToken);
        return safetyBackupPath ?? currentDatabasePath;
    }

    public static void WriteCsvTemplates(string destinationDirectory)
        => WriteCsvTemplates(destinationDirectory, null);

    public static void WriteCsvTemplates(string destinationDirectory, CsvImportModule module)
        => WriteCsvTemplates(destinationDirectory, (CsvImportModule?)module);

    private static void WriteCsvTemplates(string destinationDirectory, CsvImportModule? module)
    {
        Directory.CreateDirectory(destinationDirectory);
        var templateNames = module switch
        {
            CsvImportModule.ProductsAndStock => new[]
                { "categories.csv", "products.csv", "opening_stock.csv" },
            CsvImportModule.CustomersAndSuppliers => new[] { "customers.csv", "suppliers.csv" },
            CsvImportModule.SalesAndBilling => new[] { "sales_invoices.csv", "sales_invoice_lines.csv" },
            CsvImportModule.Purchases => new[] { "purchase_invoices.csv", "purchase_invoice_lines.csv" },
            _ => Templates.Keys.ToArray()
        };
        var existingTemplate = templateNames
            .Select(fileName => Path.Combine(destinationDirectory, fileName))
            .FirstOrDefault(File.Exists);
        if (existingTemplate is not null)
        {
            throw new IOException($"Template already exists and was not overwritten: {existingTemplate}");
        }

        foreach (var fileName in templateNames)
        {
            File.WriteAllText(Path.Combine(destinationDirectory, fileName),
                Templates[fileName] + Environment.NewLine);
        }
    }

    public static async Task<CsvImportResult> ImportCsvDirectoryAsync(string directory,
        DbContextOptions<HisabProDbContext>? databaseOptions = null,
        CancellationToken cancellationToken = default)
        => await ImportCsvDirectoryCoreAsync(directory, null, databaseOptions, cancellationToken);

    public static async Task<CsvImportResult> ImportCsvModuleAsync(string directory, CsvImportModule module,
        DbContextOptions<HisabProDbContext>? databaseOptions = null,
        CancellationToken cancellationToken = default)
        => await ImportCsvDirectoryCoreAsync(directory, module, databaseOptions, cancellationToken);

    private static async Task<CsvImportResult> ImportCsvDirectoryCoreAsync(string directory,
        CsvImportModule? module, DbContextOptions<HisabProDbContext>? databaseOptions,
        CancellationToken cancellationToken)
    {
        if (databaseOptions is null && LocalDatabase.IsPairedClient)
            throw new InvalidOperationException("Import CSV files on the business host so all paired devices use the same imported records.");
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The CSV folder does not exist: {directory}");
        }

        await using var database = new HisabProDbContext(databaseOptions ?? LocalDatabase.CreateOptions());
        if (module is null &&
            (await database.Products.AnyAsync(cancellationToken) ||
             await database.Customers.AnyAsync(cancellationToken) ||
             await database.Suppliers.AnyAsync(cancellationToken) ||
             await database.SalesInvoices.AnyAsync(cancellationToken) ||
             await database.PurchaseInvoices.AnyAsync(cancellationToken) ||
             await database.BusinessExpenses.AnyAsync(cancellationToken)))
        {
            throw new InvalidOperationException("CSV migration is available only while the business database is empty. Back up existing data before starting a separate migration.");
        }
        if (module is { } selectedModule &&
            await IsModuleAlreadyImportedAsync(database, selectedModule, cancellationToken))
        {
            throw new InvalidOperationException($"The {selectedModule} module already contains data. Export a backup before importing this module again.");
        }

        var categories = module is null or CsvImportModule.ProductsAndStock
            ? ReadCsv(directory, "categories.csv") : [];
        var products = module is null or CsvImportModule.ProductsAndStock
            ? ReadCsv(directory, "products.csv") : [];
        var customers = module is null or CsvImportModule.CustomersAndSuppliers
            ? ReadCsv(directory, "customers.csv") : [];
        var suppliers = module is null or CsvImportModule.CustomersAndSuppliers
            ? ReadCsv(directory, "suppliers.csv") : [];
        var openingStock = module is null or CsvImportModule.ProductsAndStock
            ? ReadCsv(directory, "opening_stock.csv") : [];
        var salesInvoices = module is null or CsvImportModule.SalesAndBilling
            ? ReadCsv(directory, "sales_invoices.csv") : [];
        var salesLines = module is null or CsvImportModule.SalesAndBilling
            ? ReadCsv(directory, "sales_invoice_lines.csv") : [];
        var purchaseInvoices = module is null or CsvImportModule.Purchases
            ? ReadCsv(directory, "purchase_invoices.csv") : [];
        var purchaseLines = module is null or CsvImportModule.Purchases
            ? ReadCsv(directory, "purchase_invoice_lines.csv") : [];
        if (products.Count == 0 && customers.Count == 0 && suppliers.Count == 0 &&
            categories.Count == 0 && openingStock.Count == 0 && salesInvoices.Count == 0 &&
            salesLines.Count == 0 && purchaseInvoices.Count == 0 && purchaseLines.Count == 0)
        {
            throw new InvalidDataException("The selected folder has no import rows. Fill in at least one CSV template before importing.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var categoryMap = new Dictionary<string, ProductCategory>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in categories)
        {
            var name = Required(row, "name");
            if (categoryMap.ContainsKey(name))
            {
                throw RowError(row, $"Duplicate category '{name}'.");
            }

            var category = new ProductCategory
            {
                Name = name,
                Description = Optional(row, "description"),
                AttributeDefinitionsJson = Optional(row, "attributeDefinitionsJson") ?? "[]"
            };
            categoryMap.Add(name, category);
            database.ProductCategories.Add(category);
        }

        var productMap = await database.Products
            .AsNoTracking()
            .ToDictionaryAsync(product => product.Sku, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var row in products)
        {
            var sku = Required(row, "sku");
            if (productMap.ContainsKey(sku))
            {
                throw RowError(row, $"Duplicate product SKU '{sku}'.");
            }

            var categoryName = Optional(row, "categoryName") ?? "General";
            if (!categoryMap.TryGetValue(categoryName, out var category))
            {
                category = new ProductCategory { Name = categoryName };
                categoryMap.Add(categoryName, category);
                database.ProductCategories.Add(category);
            }

            var product = new Product
            {
                Category = category,
                Name = Required(row, "name"),
                Sku = sku,
                Barcode = Optional(row, "barcode"),
                Description = Optional(row, "description"),
                BaseUnitCode = Required(row, "baseUnitCode"),
                AttributesJson = Optional(row, "attributesJson") ?? "{}",
                HsnSac = Optional(row, "hsnSac"),
                GstRatePercent = Number(row, "gstRatePercent"),
                PurchasePrice = Number(row, "purchasePrice"),
                SellingPrice = Number(row, "sellingPrice"),
                ReorderLevel = Number(row, "reorderLevel"),
                IsActive = Boolean(row, "isActive", true)
            };
            productMap.Add(sku, product);
            database.Products.Add(product);
        }

        foreach (var row in customers)
        {
            database.Customers.Add(new Customer
            {
                Name = Required(row, "name"),
                ContactPerson = Optional(row, "contactPerson"),
                Gstin = Optional(row, "gstin"),
                PhoneNumber = Optional(row, "phoneNumber"),
                AlternatePhoneNumber = Optional(row, "alternatePhoneNumber"),
                EmailAddress = Optional(row, "emailAddress"),
                AddressLine1 = Optional(row, "addressLine1"),
                AddressLine2 = Optional(row, "addressLine2"),
                City = Optional(row, "city"),
                State = Optional(row, "state"),
                StateCode = Optional(row, "stateCode"),
                PostalCode = Optional(row, "postalCode"),
                CreditLimit = Number(row, "creditLimit"),
                Notes = Optional(row, "notes"),
                IsActive = Boolean(row, "isActive", true)
            });
        }

        foreach (var row in suppliers)
        {
            database.Suppliers.Add(new Supplier
            {
                FirmName = Required(row, "firmName"),
                OwnerName = Optional(row, "ownerName"),
                Gstin = Optional(row, "gstin"),
                PhoneNumber = Optional(row, "phoneNumber"),
                AlternatePhoneNumber = Optional(row, "alternatePhoneNumber"),
                EmailAddress = Optional(row, "emailAddress"),
                AddressLine1 = Optional(row, "addressLine1"),
                AddressLine2 = Optional(row, "addressLine2"),
                City = Optional(row, "city"),
                State = Optional(row, "state"),
                StateCode = Optional(row, "stateCode"),
                PostalCode = Optional(row, "postalCode"),
                Notes = Optional(row, "notes"),
                IsActive = Boolean(row, "isActive", true)
            });
        }

        var salesMap = new Dictionary<string, SalesInvoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in salesInvoices)
        {
            var number = Required(row, "invoiceNumber");
            if (salesMap.ContainsKey(number))
            {
                throw RowError(row, $"Duplicate sales invoice number '{number}'.");
            }

            var invoice = new SalesInvoice
            {
                InvoiceNumber = number,
                IssuedAtUtc = Date(row, "issuedAtUtc"),
                CustomerName = Required(row, "customerName"),
                CustomerGstin = Optional(row, "customerGstin"),
                CustomerPhoneNumber = Optional(row, "customerPhoneNumber"),
                SellerStateCode = Required(row, "sellerStateCode"),
                PlaceOfSupplyStateCode = Required(row, "placeOfSupplyStateCode"),
                PricesIncludeGst = Boolean(row, "pricesIncludeGst"),
                TaxableAmount = Number(row, "taxableAmount"),
                DiscountAmount = Number(row, "discountAmount"),
                CgstAmount = Number(row, "cgstAmount"),
                SgstAmount = Number(row, "sgstAmount"),
                IgstAmount = Number(row, "igstAmount"),
                GrandTotal = Number(row, "grandTotal"),
                AmountPaid = Number(row, "amountPaid"),
                PaymentMode = Optional(row, "paymentMode") ?? "Other"
            };
            salesMap.Add(number, invoice);
            database.SalesInvoices.Add(invoice);
        }

        var purchaseMap = new Dictionary<string, PurchaseInvoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in purchaseInvoices)
        {
            var number = Required(row, "purchaseNumber");
            if (purchaseMap.ContainsKey(number))
            {
                throw RowError(row, $"Duplicate purchase number '{number}'.");
            }

            var invoice = new PurchaseInvoice
            {
                PurchaseNumber = number,
                SupplierName = Required(row, "supplierName"),
                SupplierInvoiceNumber = Optional(row, "supplierInvoiceNumber"),
                SupplierGstin = Optional(row, "supplierGstin"),
                SellerStateCode = Required(row, "sellerStateCode"),
                SupplierStateCode = Required(row, "supplierStateCode"),
                PricesIncludeGst = Boolean(row, "pricesIncludeGst"),
                PurchasedAtUtc = Date(row, "purchasedAtUtc"),
                TaxableAmount = Number(row, "taxableAmount"),
                DiscountAmount = Number(row, "discountAmount"),
                CgstAmount = Number(row, "cgstAmount"),
                SgstAmount = Number(row, "sgstAmount"),
                IgstAmount = Number(row, "igstAmount"),
                AdditionalCharges = Number(row, "additionalCharges"),
                GrandTotal = Number(row, "grandTotal"),
                AmountPaid = Number(row, "amountPaid"),
                PaymentMode = Optional(row, "paymentMode") ?? "Other"
            };
            purchaseMap.Add(number, invoice);
            database.PurchaseInvoices.Add(invoice);
        }

        await database.SaveChangesAsync(cancellationToken);

        foreach (var row in openingStock)
        {
            var sku = Required(row, "sku");
            if (!productMap.TryGetValue(sku, out var product))
            {
                throw RowError(row, $"Opening stock references unknown SKU '{sku}'.");
            }

            database.StockMovements.Add(new StockMovement
            {
                ProductId = product.Id,
                Type = StockMovementType.Opening,
                QuantityInBaseUnit = Number(row, "quantity"),
                BaseUnitCode = Optional(row, "unitCode") ?? product.BaseUnitCode,
                Reference = "Opening stock migration",
                Notes = Optional(row, "notes"),
                OccurredAtUtc = Optional(row, "occurredAtUtc") is { } date
                    ? ParseDate(date, row)
                    : DateTime.UtcNow
            });
        }

        foreach (var row in salesLines)
        {
            var invoiceNumber = Required(row, "invoiceNumber");
            if (!salesMap.TryGetValue(invoiceNumber, out var invoice))
            {
                throw RowError(row, $"Sales line references unknown invoice '{invoiceNumber}'.");
            }

            database.SalesInvoiceLines.Add(new SalesInvoiceLine
            {
                SalesInvoiceId = invoice.Id,
                ProductId = ProductId(row, productMap),
                ItemName = Required(row, "itemName"),
                UnitCode = Required(row, "unitCode"),
                HsnSac = Optional(row, "hsnSac"),
                Quantity = Number(row, "quantity"),
                UnitPrice = Number(row, "unitPrice"),
                DiscountPercent = Number(row, "discountPercent"),
                GstRatePercent = Number(row, "gstRatePercent"),
                TaxableAmount = Number(row, "taxableAmount"),
                CgstAmount = Number(row, "cgstAmount"),
                SgstAmount = Number(row, "sgstAmount"),
                IgstAmount = Number(row, "igstAmount"),
                LineTotal = Number(row, "lineTotal")
            });
        }

        foreach (var row in purchaseLines)
        {
            var invoiceNumber = Required(row, "purchaseNumber");
            if (!purchaseMap.TryGetValue(invoiceNumber, out var invoice))
            {
                throw RowError(row, $"Purchase line references unknown purchase '{invoiceNumber}'.");
            }

            database.PurchaseInvoiceLines.Add(new PurchaseInvoiceLine
            {
                PurchaseInvoiceId = invoice.Id,
                ProductId = ProductId(row, productMap),
                ItemName = Required(row, "itemName"),
                UnitCode = Required(row, "unitCode"),
                HsnSac = Optional(row, "hsnSac"),
                Quantity = Number(row, "quantity"),
                UnitPrice = Number(row, "unitPrice"),
                DiscountPercent = Number(row, "discountPercent"),
                GstRatePercent = Number(row, "gstRatePercent"),
                TaxableAmount = Number(row, "taxableAmount"),
                CgstAmount = Number(row, "cgstAmount"),
                SgstAmount = Number(row, "sgstAmount"),
                IgstAmount = Number(row, "igstAmount"),
                LineTotal = Number(row, "lineTotal")
            });
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CsvImportResult(categories.Count, products.Count, customers.Count, suppliers.Count,
            openingStock.Count, salesMap.Count, purchaseMap.Count);
    }

    private static async Task<bool> IsModuleAlreadyImportedAsync(HisabProDbContext database,
        CsvImportModule module, CancellationToken cancellationToken) =>
        module switch
        {
            CsvImportModule.ProductsAndStock =>
                await database.ProductCategories.AnyAsync(cancellationToken) ||
                await database.Products.AnyAsync(cancellationToken) ||
                await database.StockMovements.AnyAsync(cancellationToken),
            CsvImportModule.CustomersAndSuppliers =>
                await database.Customers.AnyAsync(cancellationToken) ||
                await database.Suppliers.AnyAsync(cancellationToken),
            CsvImportModule.SalesAndBilling =>
                await database.SalesInvoices.AnyAsync(cancellationToken),
            CsvImportModule.Purchases =>
                await database.PurchaseInvoices.AnyAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(module), module, "Unknown CSV import module.")
        };

    public static string ParseCsv(string text, out List<string[]> records)
    {
        records = [];
        var row = new List<string>();
        var field = new System.Text.StringBuilder();
        var inQuotes = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (inQuotes)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else if (character == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    field.Append(character);
                }
            }
            else if (character == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (character == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character is '\r' or '\n')
            {
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }
                row.Add(field.ToString());
                field.Clear();
                if (row.Any(value => value.Length > 0))
                {
                    records.Add(row.ToArray());
                }
                row.Clear();
            }
            else
            {
                field.Append(character);
            }
        }

        if (inQuotes)
        {
            return "CSV contains a quoted field that is not closed.";
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            if (row.Any(value => value.Length > 0))
            {
                records.Add(row.ToArray());
            }
        }
        return string.Empty;
    }

    private static async Task CopyDatabaseAsync(string sourcePath, string destinationPath,
        CancellationToken cancellationToken)
    {
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        await source.OpenAsync(cancellationToken);
        await destination.OpenAsync(cancellationToken);
        await Task.Run(() => source.BackupDatabase(destination), cancellationToken);
    }

    private static async Task ValidateBackupAsync(string backupPath, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backupPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory';";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) != 1)
        {
            throw new InvalidDataException("The selected file is not a HisabPro database backup.");
        }
    }

    private static async Task<string> CreateSafetyBackupAsync(string directory, int retentionCount,
        string protectedBackupPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("Choose a backup folder before restoring so current data can be protected.");
        }
        var sourceDirectory = Path.GetFullPath(Path.GetDirectoryName(LocalDatabase.GetDatabasePath())!);
        if (sourceDirectory.Equals(Path.GetFullPath(directory),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a backup folder different from the database folder.");
        }
        Directory.CreateDirectory(directory);
        var sourcePath = LocalDatabase.GetDatabasePath();
        var safetyPath = Path.Combine(directory,
            $"{BackupPrefix}{DateTime.Now:yyyyMMdd-HHmmss-fff}-before-restore.db");
        await CopyDatabaseAsync(sourcePath, safetyPath, cancellationToken);
        PruneBackups(directory, retentionCount, safetyPath, protectedBackupPath);
        return safetyPath;
    }

    private static void PruneBackups(string directory, int retentionCount, string newestBackup,
        string? protectedBackupPath = null)
    {
        var keepCount = Math.Clamp(retentionCount, 1, 365);
        var backups = Directory.EnumerateFiles(directory, $"{BackupPrefix}*.db")
            .Select(Path.GetFullPath)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
        var keep = backups.Take(keepCount).Append(Path.GetFullPath(newestBackup))
            .ToHashSet(StringComparer.Ordinal);
        if (protectedBackupPath is not null)
        {
            keep.Add(Path.GetFullPath(protectedBackupPath));
        }
        foreach (var oldBackup in backups.Where(path => !keep.Contains(path)))
        {
            File.Delete(oldBackup);
        }
    }

    private static List<Dictionary<string, string>> ReadCsv(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            return [];
        }

        var error = ParseCsv(File.ReadAllText(path), out var records);
        if (!string.IsNullOrEmpty(error))
        {
            throw new InvalidDataException($"{fileName}: {error}");
        }
        if (records.Count == 0)
        {
            return [];
        }

        var headers = records[0].Select(header => header.Trim().TrimStart('\uFEFF'))
            .ToArray();
        if (headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
        {
            throw new InvalidDataException($"{fileName}: duplicate CSV column names are not allowed.");
        }

        var rows = new List<Dictionary<string, string>>();
        for (var rowIndex = 1; rowIndex < records.Count; rowIndex++)
        {
            var values = records[rowIndex];
            if (values.Length != headers.Length)
            {
                throw new InvalidDataException($"{fileName}, row {rowIndex + 1}: expected {headers.Length} values, found {values.Length}.");
            }

            var row = headers.Select((header, index) => (header, value: values[index].Trim()))
                .ToDictionary(item => item.header, item => item.value, StringComparer.OrdinalIgnoreCase);
            row["_file"] = fileName;
            row["_line"] = (rowIndex + 1).ToString(CultureInfo.InvariantCulture);
            rows.Add(row);
        }
        return rows;
    }

    private static string Required(IReadOnlyDictionary<string, string> row, string name)
    {
        if (!row.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw RowError(row, $"Required column '{name}' is missing or empty.");
        }
        return value;
    }

    private static string? Optional(IReadOnlyDictionary<string, string> row, string name) =>
        row.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static decimal Number(IReadOnlyDictionary<string, string> row, string name)
    {
        var value = Optional(row, name);
        if (value is null)
        {
            return 0m;
        }
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result))
        {
            throw RowError(row, $"Column '{name}' must be a number using a dot as the decimal separator.");
        }
        return result;
    }

    private static bool Boolean(IReadOnlyDictionary<string, string> row, string name, bool defaultValue = false)
    {
        var value = Optional(row, name);
        if (value is null)
        {
            return defaultValue;
        }
        if (bool.TryParse(value, out var result))
        {
            return result;
        }
        return value switch
        {
            "1" or "yes" or "Yes" => true,
            "0" or "no" or "No" => false,
            _ => throw RowError(row, $"Column '{name}' must be true or false.")
        };
    }

    private static DateTime Date(IReadOnlyDictionary<string, string> row, string name) =>
        ParseDate(Required(row, name), row);

    private static DateTime ParseDate(string value, IReadOnlyDictionary<string, string> row)
    {
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var result))
        {
            throw RowError(row, $"Date '{value}' is invalid. Use ISO 8601, for example 2026-04-15 or 2026-04-15T10:30:00Z.");
        }
        return result.UtcDateTime;
    }

    private static int? ProductId(IReadOnlyDictionary<string, string> row,
        IReadOnlyDictionary<string, Product> products)
    {
        var sku = Optional(row, "sku");
        if (sku is null)
        {
            return null;
        }
        if (!products.TryGetValue(sku, out var product))
        {
            throw RowError(row, $"Invoice line references unknown SKU '{sku}'.");
        }
        return product.Id;
    }

    private static InvalidDataException RowError(IReadOnlyDictionary<string, string> row, string message) =>
        new($"CSV import error in {row.GetValueOrDefault("_file", "CSV data")}, row {row.GetValueOrDefault("_line", "?")}: {message}");
}
