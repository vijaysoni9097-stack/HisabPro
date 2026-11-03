using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record ProductCategoryOption(
    int Id,
    string Name,
    string AttributeDefinitionsJson)
{
    public override string ToString() => Name;
}

public sealed record ProductStockRow(
    int Id,
    string Name,
    string Sku,
    string CategoryName,
    string UnitCode,
    string? Barcode,
    decimal SellingPrice,
    decimal GstRatePercent,
    decimal ReorderLevel,
    decimal StockOnHand,
    bool IsActive,
    string AttributesSummary)
{
    public bool IsLowStock => ReorderLevel > 0 && StockOnHand <= ReorderLevel;
}

public partial class ProductAttributeFieldViewModel : ObservableObject
{
    public ProductAttributeFieldViewModel(
        string name,
        string dataType,
        string? value = null,
        bool isRequired = false)
    {
        Name = name;
        DataType = dataType;
        IsRequired = isRequired;
        this.value = value ?? string.Empty;
    }

    public string Name { get; }
    public string DataType { get; }
    public bool IsRequired { get; }
    public string Label => IsRequired ? $"{Name} *" : Name;

    [ObservableProperty]
    private string value;
}

public partial class ProductStockViewModel : ObservableObject
{
    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private string selectedFilter = "All items";

    [ObservableProperty]
    private ProductCategoryOption? selectedCategory;

    [ObservableProperty]
    private ProductStockRow? selectedStockItem;

    [ObservableProperty]
    private string productName = string.Empty;

    [ObservableProperty]
    private string sku = string.Empty;

    [ObservableProperty]
    private string barcode = string.Empty;

    [ObservableProperty]
    private string description = string.Empty;

    [ObservableProperty]
    private string baseUnitCode = "each";

    [ObservableProperty]
    private string hsnSac = string.Empty;

    [ObservableProperty]
    private decimal gstRatePercent;

    [ObservableProperty]
    private decimal purchasePrice;

    [ObservableProperty]
    private decimal sellingPrice;

    [ObservableProperty]
    private decimal reorderLevel;

    [ObservableProperty]
    private decimal openingStock;

    [ObservableProperty]
    private ProductCategoryOption? selectedManagedCategory;

    [ObservableProperty]
    private string categoryEditorName = string.Empty;

    [ObservableProperty]
    private string categoryEditorAttributes = string.Empty;

    [ObservableProperty]
    private bool isEditingCategory;

    [ObservableProperty]
    private string adjustmentProductSearch = string.Empty;

    [ObservableProperty]
    private ProductStockRow? adjustmentProduct;

    [ObservableProperty]
    private decimal stockAdjustmentQuantity;

    [ObservableProperty]
    private string stockAdjustmentNote = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool isEditing;

    [ObservableProperty]
    private bool showCategoryEditor;

    [ObservableProperty]
    private bool showLowStockOnly;

    [ObservableProperty]
    private int totalProductCount;

    [ObservableProperty]
    private int lowStockCount;

    [ObservableProperty]
    private int categoryCount;

    public ObservableCollection<ProductStockRow> Products { get; } = [];
    public ObservableCollection<ProductStockRow> FilteredProducts { get; } = [];
    public ObservableCollection<ProductCategoryOption> Categories { get; } = [];
    public ObservableCollection<ProductStockRow> AdjustmentProducts { get; } = [];
    public ObservableCollection<ProductAttributeFieldViewModel> AttributeFields { get; } = [];
    public ObservableCollection<string> ProductFilters { get; } = ["All items", "Low stock", "Inactive"];

    public bool HasNoProducts => FilteredProducts.Count == 0;
    public bool HasAttributeFields => AttributeFields.Count > 0;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public bool HasSelectedCategory => SelectedCategory is not null;
    public bool HasSelectedManagedCategory => SelectedManagedCategory is not null;
    public bool HasSelectedProduct => SelectedStockItem is not null;
    public string CategorySaveButtonText => IsEditingCategory ? "Save category changes" : "Create category";
    public bool IsNewProduct => !IsEditing;
    public string ProductFormTitle => IsEditing ? "Edit product" : "Add product";
    public string SaveProductButtonText => IsEditing ? "Save changes" : "Create product";
    public string ProductActiveActionText => SelectedStockItem?.IsActive == true
        ? "Archive selected product"
        : "Activate selected product";

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    partial void OnSelectedFilterChanged(string value)
    {
        ShowLowStockOnly = value == "Low stock";
        ApplyFilters();
    }

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNewProduct));
        OnPropertyChanged(nameof(ProductFormTitle));
        OnPropertyChanged(nameof(SaveProductButtonText));
    }

    partial void OnSelectedCategoryChanged(ProductCategoryOption? value)
    {
        OnPropertyChanged(nameof(HasSelectedCategory));
        if (!IsEditing)
        {
            LoadCategoryAttributes(value, null);
        }
    }

    partial void OnSelectedManagedCategoryChanged(ProductCategoryOption? value)
    {
        OnPropertyChanged(nameof(HasSelectedManagedCategory));
        IsEditingCategory = value is not null;
        CategoryEditorName = value?.Name ?? string.Empty;
        CategoryEditorAttributes = value is null
            ? string.Empty
            : FormatAttributeDefinitions(value.AttributeDefinitionsJson);
        OnPropertyChanged(nameof(CategorySaveButtonText));
    }

    partial void OnIsEditingCategoryChanged(bool value) =>
        OnPropertyChanged(nameof(CategorySaveButtonText));

    partial void OnSelectedStockItemChanged(ProductStockRow? value)
    {
        OnPropertyChanged(nameof(HasSelectedProduct));
        OnPropertyChanged(nameof(ProductActiveActionText));
        if (value is not null)
        {
            AdjustmentProduct = value.IsActive ? value : null;
        }
    }

    partial void OnAdjustmentProductChanged(ProductStockRow? value) =>
        OnPropertyChanged(nameof(AdjustmentAvailableStock));

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public decimal AdjustmentAvailableStock => AdjustmentProduct?.StockOnHand ?? 0;

    public async Task LoadAsync()
    {
        ErrorMessage = string.Empty;
        try
        {
            await LoadDataAsync();
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load products from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load products: {exception.Message}";
        }
    }

    private async Task LoadDataAsync()
    {
        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        var categories = await database.ProductCategories
            .AsNoTracking()
            .OrderBy(category => category.Name)
            .Select(category => new ProductCategoryOption(
                category.Id,
                category.Name,
                category.AttributeDefinitionsJson))
            .ToListAsync();

        Categories.Clear();
        SelectedManagedCategory = null;
        foreach (var category in categories)
        {
            Categories.Add(category);
        }
        CategoryCount = categories.Count;

        var products = await database.Products
            .AsNoTracking()
            .OrderBy(product => product.Name)
            .Select(product => new
            {
                product.Id,
                product.Name,
                product.Sku,
                CategoryName = product.Category!.Name,
                product.BaseUnitCode,
                product.Barcode,
                product.SellingPrice,
                product.GstRatePercent,
                product.ReorderLevel,
                product.AttributesJson,
                product.IsActive
            })
            .ToListAsync();

        var productIds = products.Select(product => product.Id).ToArray();
        var movements = await database.StockMovements
            .AsNoTracking()
            .Where(movement => productIds.Contains(movement.ProductId))
            .ToListAsync();

        var rows = products.Select(product =>
        {
            var balance = StockBalance.Calculate(movements.Where(movement => movement.ProductId == product.Id));
            return new ProductStockRow(
                product.Id,
                product.Name,
                product.Sku,
                product.CategoryName,
                product.BaseUnitCode,
                product.Barcode,
                product.SellingPrice,
                product.GstRatePercent,
                product.ReorderLevel,
                balance,
                product.IsActive,
                FormatAttributes(product.AttributesJson));
        }).ToList();

        Products.Clear();
        foreach (var row in rows)
        {
            Products.Add(row);
        }

        if (SelectedStockItem is not null)
        {
            SelectedStockItem = rows.FirstOrDefault(row => row.Id == SelectedStockItem.Id);
        }

        if (AdjustmentProduct is not null)
        {
            AdjustmentProduct = rows.FirstOrDefault(row =>
                row.Id == AdjustmentProduct.Id && row.IsActive);
        }

        TotalProductCount = rows.Count(row => row.IsActive);
        LowStockCount = rows.Count(row => row.IsActive && row.ReorderLevel > 0 && row.StockOnHand <= row.ReorderLevel);
        if (!IsEditing && SelectedCategory is null)
        {
            SelectedCategory = Categories.FirstOrDefault();
        }
        UpdateAdjustmentProducts();
        ApplyFilters();
    }

    [RelayCommand]
    private async Task SaveCategoryAsync()
    {
        ClearMessages();
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        var categoryName = CategoryEditorName.Trim();
        if (categoryName.Length is 0 or > 120)
        {
            ErrorMessage = "Enter a category name (up to 120 characters).";
            return;
        }

        var definitions = ParseAttributeDefinitions(CategoryEditorAttributes, out var parseError);
        if (parseError is not null)
        {
            ErrorMessage = parseError;
            return;
        }
        if (SelectedManagedCategory is not null)
        {
            var existingDefinitions = ReadDefinitions(SelectedManagedCategory.AttributeDefinitionsJson)
                .ToDictionary(definition => definition.Name, StringComparer.OrdinalIgnoreCase);
            definitions = definitions.Select(definition =>
                existingDefinitions.TryGetValue(definition.Name, out var existing)
                    ? definition with { Options = existing.Options }
                    : definition).ToArray();
        }

        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        try
        {
            var currentCategoryId = IsEditingCategory ? SelectedManagedCategory?.Id : null;
            if (await database.ProductCategories.AnyAsync(category =>
                    category.Name.ToLower() == categoryName.ToLower() &&
                    (currentCategoryId == null || category.Id != currentCategoryId)))
            {
                ErrorMessage = "A category with this name already exists.";
                return;
            }

            ProductCategory category;
            if (currentCategoryId is int categoryId)
            {
                category = await database.ProductCategories.SingleAsync(item => item.Id == categoryId);
                category.Name = categoryName;
                category.AttributeDefinitionsJson = JsonSerializer.Serialize(definitions);
            }
            else
            {
                category = new ProductCategory
                {
                    Name = categoryName,
                    AttributeDefinitionsJson = JsonSerializer.Serialize(definitions)
                };
                database.ProductCategories.Add(category);
            }

            await database.SaveChangesAsync();
            var savedCategoryId = category.Id;
            var wasEditing = currentCategoryId is not null;
            await LoadAsync();
            SelectedManagedCategory = Categories.FirstOrDefault(item => item.Id == savedCategoryId);
            SelectedCategory = Categories.FirstOrDefault(category =>
                string.Equals(category.Name, categoryName, StringComparison.OrdinalIgnoreCase));
            StatusMessage = $"Category “{categoryName}” {(wasEditing ? "updated" : "created")}.";
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not save category: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not save category in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not save category: {exception.Message}";
        }
    }

    [RelayCommand]
    private void StartNewCategory()
    {
        ClearMessages();
        SelectedManagedCategory = null;
    }


    [RelayCommand]
    private async Task SaveProductAsync()
    {
        ClearMessages();
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }

        if (!ValidateProduct(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        var attributes = AttributeFields
            .Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .ToDictionary(field => field.Name, field => field.Value.Trim(), StringComparer.OrdinalIgnoreCase);

        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var currentProductId = IsEditing ? SelectedStockItem?.Id : null;
            var normalizedSku = Sku.Trim().ToUpperInvariant();
            var hasDuplicateSku = await database.Products.AnyAsync(item =>
                item.Sku.ToUpper() == normalizedSku &&
                (currentProductId == null || item.Id != currentProductId));
            if (hasDuplicateSku)
            {
                ErrorMessage = "Another product already uses this SKU, ignoring letter case.";
                return;
            }

            var normalizedBarcode = Barcode.Trim().ToUpperInvariant();
            if (normalizedBarcode.Length > 0)
            {
                var hasDuplicateBarcode = await database.Products.AnyAsync(item =>
                    item.Barcode != null &&
                    item.Barcode.ToUpper() == normalizedBarcode &&
                    (currentProductId == null || item.Id != currentProductId));
                if (hasDuplicateBarcode)
                {
                    ErrorMessage = "Another product already uses this barcode, ignoring letter case.";
                    return;
                }
            }

            Product product;
            if (IsEditing && SelectedStockItem is not null)
            {
                product = await database.Products.SingleAsync(item => item.Id == SelectedStockItem.Id);
                product.CategoryId = SelectedCategory!.Id;
                product.Name = ProductName.Trim();
                product.Sku = Sku.Trim();
                product.Barcode = EmptyToNull(Barcode);
                product.Description = EmptyToNull(Description);
                product.BaseUnitCode = BaseUnitCode.Trim();
                product.AttributesJson = JsonSerializer.Serialize(attributes);
                product.HsnSac = EmptyToNull(HsnSac);
                product.GstRatePercent = GstRatePercent;
                product.PurchasePrice = purchasePrice;
                product.SellingPrice = sellingPrice;
                product.ReorderLevel = ReorderLevel;
            }
            else
            {
                product = new Product
                {
                    CategoryId = SelectedCategory!.Id,
                    Name = ProductName.Trim(),
                    Sku = Sku.Trim(),
                    Barcode = EmptyToNull(Barcode),
                    Description = EmptyToNull(Description),
                    BaseUnitCode = BaseUnitCode.Trim(),
                    AttributesJson = JsonSerializer.Serialize(attributes),
                    HsnSac = EmptyToNull(HsnSac),
                    GstRatePercent = GstRatePercent,
                    PurchasePrice = PurchasePrice,
                    SellingPrice = SellingPrice,
                    ReorderLevel = ReorderLevel
                };
                database.Products.Add(product);
            }

            await database.SaveChangesAsync();

            if (!IsEditing && OpeningStock > 0)
            {
                database.StockMovements.Add(new StockMovement
                {
                    ProductId = product.Id,
                    Type = StockMovementType.Opening,
                    QuantityInBaseUnit = OpeningStock,
                    BaseUnitCode = product.BaseUnitCode,
                    Reference = $"OPENING-{product.Sku.Trim()}",
                    Notes = "Opening stock entered while creating product"
                });
            }

            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            var savedName = ProductName.Trim();
            var wasEditing = IsEditing;
            ResetProductForm();
            StatusMessage = $"Product “{savedName}” {(wasEditing ? "updated" : "created")}.";
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not save product. Check that its SKU and barcode are unique. {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not save product in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not save product: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task EditProductAsync(ProductStockRow? row)
    {
        ClearMessages();
        if (row is null)
        {
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var product = await database.Products.AsNoTracking().SingleAsync(item => item.Id == row.Id);
            IsEditing = true;
            SelectedStockItem = row;
            SelectedCategory = Categories.FirstOrDefault(category => category.Id == product.CategoryId);
            ProductName = product.Name;
            Sku = product.Sku;
            Barcode = product.Barcode ?? string.Empty;
            Description = product.Description ?? string.Empty;
            BaseUnitCode = product.BaseUnitCode;
            HsnSac = product.HsnSac ?? string.Empty;
            GstRatePercent = product.GstRatePercent;
            PurchasePrice = product.PurchasePrice;
            SellingPrice = product.SellingPrice;
            ReorderLevel = product.ReorderLevel;
            OpeningStock = 0;
            LoadCategoryAttributes(SelectedCategory, product.AttributesJson);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load product for editing: {exception.Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load product for editing: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task SetProductActiveAsync(ProductStockRow? row)
    {
        ClearMessages();
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (row is null)
        {
            return;
        }

        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
        try
        {
            var product = await database.Products.SingleAsync(item => item.Id == row.Id);
            product.IsActive = !product.IsActive;
            await database.SaveChangesAsync();
            StatusMessage = $"Product “{product.Name}” {(product.IsActive ? "activated" : "archived")}.";
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not update product status: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not update product status in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not update product status: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RecordStockAdjustmentAsync()
    {
        ClearMessages();
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (AdjustmentProduct is null)
        {
            ErrorMessage = "Select a product for this stock adjustment.";
            return;
        }

        if (StockAdjustmentQuantity == 0)
        {
            ErrorMessage = "Enter a non-zero quantity change. Use a negative amount to reduce stock.";
            return;
        }

        if (AdjustmentProduct.StockOnHand + StockAdjustmentQuantity < 0)
        {
            ErrorMessage = $"This adjustment would make stock negative. Current stock: {AdjustmentProduct.StockOnHand} {AdjustmentProduct.UnitCode}.";
            return;
        }

        var row = AdjustmentProduct;
        await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());

        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var product = await database.Products.SingleAsync(item => item.Id == row.Id);
            var currentBalance = StockBalance.Calculate(await database.StockMovements
                .Where(movement => movement.ProductId == product.Id)
                .ToListAsync());
            if (currentBalance + StockAdjustmentQuantity < 0)
            {
                ErrorMessage = $"This adjustment would make stock negative. Current stock: {currentBalance} {product.BaseUnitCode}.";
                return;
            }

            database.StockMovements.Add(new StockMovement
            {
                ProductId = product.Id,
                Type = StockMovementType.Adjustment,
                QuantityInBaseUnit = StockAdjustmentQuantity,
                BaseUnitCode = product.BaseUnitCode,
                Reference = $"ADJ-{Guid.NewGuid():N}",
                Notes = string.IsNullOrWhiteSpace(StockAdjustmentNote)
                    ? "Manual stock adjustment"
                    : StockAdjustmentNote.Trim()
            });
            await database.SaveChangesAsync();
            await transaction.CommitAsync();

            StatusMessage = $"Stock adjusted for “{product.Name}”.";
            StockAdjustmentQuantity = 0;
            StockAdjustmentNote = string.Empty;
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not record stock adjustment: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not record stock adjustment in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not record stock adjustment: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void StartNewProduct()
    {
        ClearMessages();
        ResetProductForm();
    }

    [RelayCommand]
    private void ToggleCategoryEditor() => ShowCategoryEditor = !ShowCategoryEditor;

    private bool ValidateProduct(out string message)
    {
        if (SelectedCategory is null)
        {
            message = "Create or select a product category first.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ProductName) || ProductName.Trim().Length > 200)
        {
            message = "Enter a product name up to 200 characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Sku) || Sku.Trim().Length > 80)
        {
            message = "Enter a unique SKU up to 80 characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(BaseUnitCode) || BaseUnitCode.Trim().Length > 24)
        {
            message = "Enter a base unit such as each, kg, meter, or bag (up to 24 characters).";
            return false;
        }

        if (GstRatePercent is < 0 or > 100 ||
            PurchasePrice < 0 ||
            SellingPrice < 0 ||
            ReorderLevel < 0 ||
            OpeningStock < 0)
        {
            message = "GST, prices, reorder level, and opening stock must be zero or greater; GST cannot exceed 100%.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Barcode) && Barcode.Trim().Length > 80)
        {
            message = "Barcode must be 80 characters or fewer.";
            return false;
        }

        if (HsnSac.Trim().Length > 12)
        {
            message = "HSN/SAC must be 12 characters or fewer.";
            return false;
        }

        if (Description.Length > 2000)
        {
            message = "Description must be 2,000 characters or fewer.";
            return false;
        }

        var definitions = ReadDefinitions(SelectedCategory.AttributeDefinitionsJson);
        foreach (var definition in definitions)
        {
            var field = AttributeFields.FirstOrDefault(attribute =>
                string.Equals(attribute.Name, definition.Name, StringComparison.OrdinalIgnoreCase));
            if (definition.IsRequired && string.IsNullOrWhiteSpace(field?.Value))
            {
                message = $"Enter a value for the required {definition.Name} attribute.";
                return false;
            }

            if (definition.DataType == "number" &&
                !string.IsNullOrWhiteSpace(field?.Value) &&
                !decimal.TryParse(field.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            {
                message = $"{definition.Name} must be a number.";
                return false;
            }

            if (definition.DataType == "date" &&
                !string.IsNullOrWhiteSpace(field?.Value) &&
                !DateOnly.TryParseExact(field.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                message = $"{definition.Name} must be a date in YYYY-MM-DD format.";
                return false;
            }

            if (definition.DataType == "yes/no" &&
                !string.IsNullOrWhiteSpace(field?.Value) &&
                !new[] { "yes", "no", "true", "false" }.Contains(field.Value.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                message = $"{definition.Name} must be yes or no.";
                return false;
            }
        }

        message = string.Empty;
        return true;
    }

    private void LoadCategoryAttributes(ProductCategoryOption? category, string? currentValuesJson)
    {
        AttributeFields.Clear();
        OnPropertyChanged(nameof(HasAttributeFields));
        if (category is null)
        {
            return;
        }

        var values = DeserializeValues(currentValuesJson);
        foreach (var definition in ReadDefinitions(category.AttributeDefinitionsJson))
        {
            values.TryGetValue(definition.Name, out var value);
            AttributeFields.Add(new ProductAttributeFieldViewModel(
                definition.Name,
                definition.DataType,
                value,
                definition.IsRequired));
        }

        OnPropertyChanged(nameof(AttributeFields));
        OnPropertyChanged(nameof(HasAttributeFields));
    }

    private void ApplyFilters()
    {
        var search = SearchText.Trim();
        var result = Products.Where(row =>
        {
            if (SelectedFilter == "Inactive" && row.IsActive)
            {
                return false;
            }

            if (SelectedFilter != "Inactive" && !row.IsActive)
            {
                return false;
            }

            if (ShowLowStockOnly && !row.IsLowStock)
            {
                return false;
            }

            return search.Length == 0 ||
                   row.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   row.Sku.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   row.CategoryName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   (row.Barcode?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
        }).ToList();

        FilteredProducts.Clear();
        foreach (var product in result)
        {
            FilteredProducts.Add(product);
        }

        OnPropertyChanged(nameof(HasNoProducts));
        UpdateAdjustmentProducts();
    }

    private void UpdateAdjustmentProducts()
    {
        var search = AdjustmentProductSearch.Trim();
        var rows = Products.Where(row => row.IsActive &&
                                         (search.Length == 0 ||
                                          row.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                          row.Sku.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        AdjustmentProducts.Clear();
        foreach (var product in rows)
        {
            AdjustmentProducts.Add(product);
        }
    }

    partial void OnAdjustmentProductSearchChanged(string value) => UpdateAdjustmentProducts();

    private void ResetProductForm()
    {
        IsEditing = false;
        SelectedStockItem = null;
        ProductName = string.Empty;
        Sku = string.Empty;
        Barcode = string.Empty;
        Description = string.Empty;
        BaseUnitCode = "each";
        HsnSac = string.Empty;
        GstRatePercent = 0;
        PurchasePrice = 0;
        SellingPrice = 0;
        ReorderLevel = 0;
        OpeningStock = 0;
        SelectedCategory = Categories.FirstOrDefault();
        LoadCategoryAttributes(SelectedCategory, null);
    }

    private void ClearMessages()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
    }

    private static IReadOnlyList<ProductAttributeDefinition> ParseAttributeDefinitions(
        string input,
        out string? error)
    {
        var definitions = new List<ProductAttributeDefinition>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawName in input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = rawName.Split(':', 2, StringSplitOptions.TrimEntries);
            var name = parts[0].Trim();
            var isRequired = name.EndsWith('!');
            if (isRequired)
            {
                name = name[..^1].Trim();
            }

            var dataType = parts.Length == 2 ? parts[1].Trim().ToLowerInvariant() : "text";
            if (dataType is not ("text" or "number" or "date" or "yes/no"))
            {
                error = $"Unsupported type “{dataType}” for {name}. Use text, number, date, or yes/no.";
                return [];
            }

            if (name.Length > 60)
            {
                error = "Category attribute names must be 60 characters or fewer.";
                return [];
            }

            if (name.Length == 0)
            {
                error = "Category attribute names cannot be empty.";
                return [];
            }

            if (!names.Add(name))
            {
                error = $"The attribute “{name}” is listed more than once.";
                return [];
            }

            definitions.Add(new ProductAttributeDefinition(name, dataType, isRequired));
        }

        error = null;
        return definitions;
    }

    private static IReadOnlyList<ProductAttributeDefinition> ReadDefinitions(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<ProductAttributeDefinition>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string FormatAttributeDefinitions(string json) =>
        string.Join(", ", ReadDefinitions(json).Select(definition =>
            $"{definition.Name}{(definition.IsRequired ? "!" : string.Empty)}" +
            (definition.DataType == "text" ? string.Empty : $":{definition.DataType}")));

    private static Dictionary<string, string> DeserializeValues(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ??
                   new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string FormatAttributes(string json)
    {
        var values = DeserializeValues(json);
        return string.Join(" · ", values.Where(entry => !string.IsNullOrWhiteSpace(entry.Value))
            .Select(entry => $"{entry.Key}: {entry.Value}"));
    }

    private static string? EmptyToNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
