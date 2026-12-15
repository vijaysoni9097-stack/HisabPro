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
    public bool IsLowStock => IsActive && ReorderLevel > 0 && StockOnHand <= ReorderLevel;
    public bool IsArchived => !IsActive;
    public bool HasAttributes => !string.IsNullOrWhiteSpace(AttributesSummary);
    public string StockStatus => !IsActive ? "Archived"
        : StockOnHand <= 0 ? "Out of stock"
        : IsLowStock ? "Low stock" : "In stock";
    public string StockDisplay => $"{StockOnHand:0.####} {UnitCode}";
    public string CatalogDetail => $"{Sku} · {CategoryName}";
}

public partial class ProductAttributeFieldViewModel : ObservableObject
{
    public ProductAttributeFieldViewModel(
        string name,
        string dataType,
        string? value = null,
        bool isRequired = false,
        IReadOnlyList<string>? options = null)
    {
        Name = name;
        DataType = dataType;
        IsRequired = isRequired;
        Options = new ObservableCollection<string>(options ?? []);
        this.value = value ?? string.Empty;
    }

    public string Name { get; }
    public string DataType { get; }
    public bool IsRequired { get; }
    public ObservableCollection<string> Options { get; }
    public bool HasOptions => Options.Count > 0;
    public string Label => IsRequired ? $"{Name} *" : Name;

    [ObservableProperty]
    private string value;
}

public sealed record StockHistoryRow(string Date, string Type, string Quantity, string Note);

public partial class ProductStockViewModel : ObservableObject
{
    public IReadOnlyList<decimal> GstRateOptions => GstRateChoices.All;

    private readonly Func<HisabProDbContext> createDatabase;
    private readonly Func<bool> canWrite;
    private Dictionary<int, Product> productDetails = [];
    private Dictionary<int, List<StockMovement>> productMovements = [];
    private int? editingProductId;
    private bool synchronizingSelection;
    private bool loadingForm;
    private string formBaseline = string.Empty;
    private ProductStockRow? pendingProduct;
    private bool pendingNewProduct;

    public ProductStockViewModel() : this(
        () => new HisabProDbContext(LocalDatabase.CreateOptions()),
        () => LicenseRuntime.CanWrite)
    {
    }

    public ProductStockViewModel(Func<HisabProDbContext> createDatabase, Func<bool> canWrite)
    {
        this.createDatabase = createDatabase;
        this.canWrite = canWrite;
        ObserveProductImage();
        HistoryBrowser = new PurchaseHistoryBrowserViewModel(createDatabase);
        formBaseline = CaptureFormState();
        PropertyChanged += (_, args) =>
        {
            if (!loadingForm && args.PropertyName is nameof(ProductName) or nameof(Sku) or
                nameof(Barcode) or nameof(Description) or nameof(BaseUnitCode) or nameof(HsnSac) or
                nameof(GstRatePercent) or nameof(PurchasePrice) or nameof(SellingPrice) or
                nameof(ReorderLevel) or nameof(OpeningStock) or nameof(SelectedCategory))
            {
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }
        };
    }

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private ProductImageViewModel productImage = new();

    private void ObserveProductImage() => ProductImage.PropertyChanged += OnProductImageChanged;

    private void OnProductImageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProductImageViewModel.HasChanges))
            OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    partial void OnProductImageChanging(ProductImageViewModel value) =>
        ProductImage.PropertyChanged -= OnProductImageChanged;

    partial void OnProductImageChanged(ProductImageViewModel value) => ObserveProductImage();

    [ObservableProperty]
    private ProductStockRow? editedProduct;

    [ObservableProperty]
    private bool canEditBaseUnit = true;

    [ObservableProperty]
    private string navigationMessage = string.Empty;

    public bool HasPendingNavigation => NavigationMessage.Length > 0;
    public bool HasUnsavedChanges => formBaseline != CaptureFormState() || ProductImage.HasChanges;
    public bool CanAdjustStock => EditedProduct?.IsActive == true;
    public bool HasStockHistory => StockHistory.Count > 0;
    public string ProductListSummary => $"{FilteredProducts.Count} of {Products.Count} items";
    public int OutOfStockCount => Products.Count(row => row.IsActive && row.StockOnHand <= 0);
    public ObservableCollection<StockHistoryRow> StockHistory { get; } = [];

    partial void OnNavigationMessageChanged(string value) => OnPropertyChanged(nameof(HasPendingNavigation));

    partial void OnEditedProductChanged(ProductStockRow? value)
    {
        OnPropertyChanged(nameof(CanAdjustStock));
        OnPropertyChanged(nameof(ProductActiveActionText));
    }

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private string selectedFilter = "Active items";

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
    private int totalProductCount;

    [ObservableProperty]
    private int lowStockCount;

    [ObservableProperty]
    private int categoryCount;

    public ObservableCollection<ProductStockRow> Products { get; } = [];
    public ObservableCollection<ProductStockRow> FilteredProducts { get; } = [];
    public ObservableCollection<ProductCategoryOption> Categories { get; } = [];
    public ObservableCollection<ProductAttributeFieldViewModel> AttributeFields { get; } = [];
    public ObservableCollection<string> ProductFilters { get; } = ["Active items", "All items", "Low stock", "Out of stock", "Archived"];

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
    public string ProductActiveActionText => EditedProduct?.IsActive == true
        ? "Archive product"
        : "Restore product";

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    partial void OnSelectedFilterChanged(string value)
    {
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
        if (!loadingForm)
        {
            // Rebuild fields during both creation and editing, retaining matching values.
            LoadCategoryAttributes(value, SerializeAttributeValues());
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

    partial void OnSelectedStockItemChanged(ProductStockRow? oldValue, ProductStockRow? newValue)
    {
        OnPropertyChanged(nameof(HasSelectedProduct));
        if (synchronizingSelection || newValue is null || newValue.Id == editingProductId)
        {
            return;
        }

        if (HasUnsavedChanges)
        {
            pendingProduct = newValue;
            pendingNewProduct = false;
            NavigationMessage = "Save this product or discard your changes to continue.";
            synchronizingSelection = true;
            SelectedStockItem = oldValue;
            synchronizingSelection = false;
            return;
        }

        ClearMessages();
        LoadProductForm(newValue);
    }

    partial void OnAdjustmentProductChanged(ProductStockRow? value) =>
        OnPropertyChanged(nameof(AdjustmentAvailableStock));

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public decimal AdjustmentAvailableStock => AdjustmentProduct?.StockOnHand ?? 0;

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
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
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadDataAsync()
    {
        await using var database = createDatabase();
        var categories = await database.ProductCategories.AsNoTracking()
            .OrderBy(category => category.Name)
            .Select(category => new ProductCategoryOption(category.Id, category.Name, category.AttributeDefinitionsJson))
            .ToListAsync();
        var products = await database.Products.AsNoTracking().Include(product => product.Category)
            .OrderBy(product => product.Name).ToListAsync();
        var movements = await database.StockMovements.AsNoTracking().ToListAsync();
        productDetails = products.ToDictionary(product => product.Id);
        productMovements = movements.GroupBy(movement => movement.ProductId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var rows = products.Select(product => new ProductStockRow(
            product.Id, product.Name, product.Sku, product.Category!.Name, product.BaseUnitCode,
            product.Barcode, product.SellingPrice, product.GstRatePercent, product.ReorderLevel,
            StockBalance.Calculate(productMovements.GetValueOrDefault(product.Id) ?? []),
            product.IsActive, FormatAttributes(product.AttributesJson))).ToList();

        var hadUnsavedChanges = HasUnsavedChanges;
        var selectedCategoryId = SelectedCategory?.Id;
        var managedCategoryId = SelectedManagedCategory?.Id;
        var attributes = SerializeAttributeValues();
        loadingForm = true;
        Categories.Clear();
        foreach (var category in categories) Categories.Add(category);
        SelectedCategory = Categories.FirstOrDefault(category => category.Id == selectedCategoryId)
            ?? (selectedCategoryId is null && IsNewProduct ? FindGeneralCategory() : null);
        SelectedManagedCategory = Categories.FirstOrDefault(category => category.Id == managedCategoryId);
        LoadCategoryAttributes(SelectedCategory, attributes);
        loadingForm = false;
        CategoryCount = categories.Count;

        Products.Clear();
        foreach (var row in rows) Products.Add(row);
        TotalProductCount = rows.Count(row => row.IsActive);
        LowStockCount = rows.Count(row => row.IsLowStock);
        OnPropertyChanged(nameof(OutOfStockCount));
        UpdateEditedStock();
        ApplyFilters();
        if (!hadUnsavedChanges && IsNewProduct) MarkFormSaved();
        else OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private ProductCategoryOption? FindGeneralCategory() => Categories.FirstOrDefault(category =>
        string.Equals(category.Name, "General", StringComparison.OrdinalIgnoreCase));

    private void UpdateEditedStock()
    {
        EditedProduct = Products.FirstOrDefault(row => row.Id == editingProductId);
        AdjustmentProduct = EditedProduct?.IsActive == true ? EditedProduct : null;
        var movements = editingProductId is int id
            ? productMovements.GetValueOrDefault(id) ?? [] : [];
        CanEditBaseUnit = movements.Count == 0;
        StockHistory.Clear();
        foreach (var movement in movements.OrderByDescending(item => item.OccurredAtUtc)
                     .ThenByDescending(item => item.Id).Take(20))
        {
            var quantity = StockBalance.Calculate([movement]);
            StockHistory.Add(new StockHistoryRow(
                movement.OccurredAtUtc.ToLocalTime().ToString("dd MMM yyyy, HH:mm"),
                movement.Type.ToString(),
                $"{quantity:+0.####;-0.####;0} {movement.BaseUnitCode}",
                movement.Notes ?? movement.Reference));
        }
        OnPropertyChanged(nameof(HasStockHistory));
    }

    [RelayCommand]
    private async Task SaveCategoryAsync()
    {
        if (IsBusy) return;
        ClearMessages();
        if (!canWrite())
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

        var definitions = ProductAttributeDefinitions.Parse(CategoryEditorAttributes, out var parseError);
        if (parseError is not null)
        {
            ErrorMessage = parseError;
            return;
        }
        await using var database = createDatabase();
        IsBusy = true;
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
            await LoadDataAsync();
            SelectedManagedCategory = Categories.FirstOrDefault(item => item.Id == savedCategoryId);
            SelectedCategory = Categories.FirstOrDefault(category =>
                string.Equals(category.Name, categoryName, StringComparison.OrdinalIgnoreCase));
            ShowCategoryEditor = false;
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
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void StartNewCategory()
    {
        ClearMessages();
        SelectedManagedCategory = null;
        CategoryEditorName = string.Empty;
        CategoryEditorAttributes = string.Empty;
        IsEditingCategory = false;
    }

    [RelayCommand]
    private async Task SaveProductAsync()
    {
        if (IsBusy) return;
        ClearMessages();
        if (!canWrite())
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }

        if (!ValidateProduct(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }
        if (ProductImage.IsBusy && ProductImage.LoadTask.IsCompleted)
        {
            ErrorMessage = "Finish choosing the product image before saving.";
            return;
        }

        var attributes = AttributeFields
            .Where(field => !string.IsNullOrWhiteSpace(field.Value))
            .ToDictionary(field => field.Name, field => field.Value.Trim(), StringComparer.OrdinalIgnoreCase);

        await using var database = createDatabase();
        IsBusy = true;
        try
        {
            await ProductImage.LoadTask;
            await using var transaction = await database.Database.BeginTransactionAsync();
            var currentProductId = editingProductId;
            var wasEditing = currentProductId is not null;
            var itemCode = Sku.Trim();
            if (itemCode.Length == 0)
            {
                var nextNumber = (await database.Products.MaxAsync(item => (int?)item.Id) ?? 0) + 1;
                do
                {
                    itemCode = $"ITEM-{nextNumber++:D4}";
                }
                while (await database.Products.AnyAsync(item => item.Sku.ToUpper() == itemCode));
            }
            var normalizedSku = itemCode.ToUpperInvariant();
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

            var categoryId = SelectedCategory?.Id;
            if (categoryId is null)
            {
                var general = await database.ProductCategories.FirstOrDefaultAsync(category => category.Name.ToLower() == "general");
                if (general is null)
                {
                    general = new ProductCategory { Name = "General" };
                    database.ProductCategories.Add(general);
                    await database.SaveChangesAsync();
                }
                categoryId = general.Id;
            }

            Product product;
            if (currentProductId is int productId)
            {
                product = await database.Products.SingleAsync(item => item.Id == productId);
                if (!string.Equals(product.BaseUnitCode, BaseUnitCode.Trim(), StringComparison.Ordinal) &&
                    await database.StockMovements.AnyAsync(movement => movement.ProductId == productId))
                {
                    ErrorMessage = "The unit cannot be changed after stock transactions have been recorded.";
                    return;
                }
                product.CategoryId = categoryId.Value;
                product.Name = ProductName.Trim();
                product.Sku = itemCode;
                product.Barcode = EmptyToNull(Barcode);
                product.Description = EmptyToNull(Description);
                product.BaseUnitCode = BaseUnitCode.Trim();
                product.AttributesJson = JsonSerializer.Serialize(attributes);
                product.HsnSac = EmptyToNull(HsnSac);
                product.GstRatePercent = GstRatePercent;
                product.PurchasePrice = PurchasePrice;
                product.SellingPrice = SellingPrice;
                product.ReorderLevel = ReorderLevel;
            }
            else
            {
                product = new Product
                {
                    CategoryId = categoryId.Value,
                    Name = ProductName.Trim(),
                    Sku = itemCode,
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

            if (ProductImage.HasChanges)
            {
                var image = await database.ProductImages.SingleOrDefaultAsync(item => item.ProductId == product.Id);
                if (ProductImage.Data is { } imageData)
                {
                    if (image is null)
                        database.ProductImages.Add(new ProductImage { ProductId = product.Id, Data = imageData });
                    else image.Data = imageData;
                }
                else if (image is not null) database.ProductImages.Remove(image);
            }

            if (!wasEditing && OpeningStock > 0)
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
            await LoadDataAsync();
            var savedRow = Products.Single(row => row.Id == product.Id);
            LoadProductForm(savedRow);
            await ProductImage.LoadTask;
            if (!wasEditing)
            {
                SearchText = string.Empty;
                SelectedFilter = "Active items";
            }
            SelectRowInList(savedRow);
            StatusMessage = $"Product “{savedName}” {(wasEditing ? "updated" : "created")}.";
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
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadProductForm(ProductStockRow row)
    {
        if (!productDetails.TryGetValue(row.Id, out var product)) return;
        loadingForm = true;
        editingProductId = product.Id;
        IsEditing = true;
        SelectedCategory = Categories.FirstOrDefault(category => category.Id == product.CategoryId);
        ProductName = product.Name;
        Sku = product.Sku;
        Barcode = product.Barcode ?? string.Empty;
        Description = product.Description ?? string.Empty;
        ProductImage = new ProductImageViewModel();
        ProductImage.Load(async () =>
        {
            await using var database = createDatabase();
            return await database.ProductImages.AsNoTracking()
                .Where(image => image.ProductId == product.Id).Select(image => image.Data).SingleOrDefaultAsync();
        });
        BaseUnitCode = product.BaseUnitCode;
        HsnSac = product.HsnSac ?? string.Empty;
        GstRatePercent = product.GstRatePercent;
        PurchasePrice = product.PurchasePrice;
        SellingPrice = product.SellingPrice;
        ReorderLevel = product.ReorderLevel;
        OpeningStock = 0;
        StockAdjustmentQuantity = 0;
        StockAdjustmentNote = string.Empty;
        LoadCategoryAttributes(SelectedCategory, product.AttributesJson);
        UpdateEditedStock();
        loadingForm = false;
        MarkFormSaved();
        CancelProductNavigation();
    }

    private void SelectRowInList(ProductStockRow? row)
    {
        synchronizingSelection = true;
        SelectedStockItem = row is not null && FilteredProducts.Contains(row) ? row : null;
        synchronizingSelection = false;
    }

    [RelayCommand]
    private async Task SetProductActiveAsync(ProductStockRow? row)
    {
        if (IsBusy) return;
        ClearMessages();
        if (!canWrite())
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (row is null)
        {
            return;
        }

        await using var database = createDatabase();
        IsBusy = true;
        try
        {
            if (HasUnsavedChanges)
            {
                ErrorMessage = "Save or discard product changes before changing its status.";
                return;
            }
            var product = await database.Products.SingleAsync(item => item.Id == row.Id);
            product.IsActive = !product.IsActive;
            await database.SaveChangesAsync();
            StatusMessage = $"Product “{product.Name}” {(product.IsActive ? "activated" : "archived")}.";
            await LoadDataAsync();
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
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RecordStockAdjustmentAsync()
    {
        if (IsBusy) return;
        ClearMessages();
        if (!canWrite())
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (HasUnsavedChanges)
        {
            ErrorMessage = "Save or discard product changes before adjusting stock.";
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

        var row = AdjustmentProduct;
        await using var database = createDatabase();

        IsBusy = true;
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var product = await database.Products.SingleAsync(item => item.Id == row.Id);
            if (!product.IsActive)
            {
                ErrorMessage = "Restore this product before adjusting its stock.";
                return;
            }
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
            await LoadDataAsync();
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
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void StartNewProduct()
    {
        ClearMessages();
        if (IsBusy) return;
        if (HasUnsavedChanges)
        {
            pendingProduct = null;
            pendingNewProduct = true;
            NavigationMessage = "Save this product or discard your changes to create a new item.";
            return;
        }
        ResetProductForm();
    }

    [RelayCommand]
    private void DiscardProductChanges()
    {
        if (IsBusy) return;
        var target = pendingProduct;
        var startNew = pendingNewProduct;
        CancelProductNavigation();
        ClearMessages();
        if (startNew) ResetProductForm();
        else if (target is not null)
        {
            LoadProductForm(target);
            SelectRowInList(target);
        }
        else if (EditedProduct is not null) LoadProductForm(EditedProduct);
        else ResetProductForm();
    }

    [RelayCommand]
    private void CancelProductNavigation()
    {
        pendingProduct = null;
        pendingNewProduct = false;
        NavigationMessage = string.Empty;
    }

    [RelayCommand]
    private void ToggleCategoryEditor()
    {
        ShowCategoryEditor = !ShowCategoryEditor;
        if (ShowCategoryEditor)
        {
            StartNewCategory();
        }
    }

    private bool ValidateProduct(out string message)
    {
        if (string.IsNullOrWhiteSpace(ProductName) || ProductName.Trim().Length > 200)
        {
            message = "Enter a product name up to 200 characters.";
            return false;
        }

        if (Sku.Trim().Length > 80)
        {
            message = "Item code must be 80 characters or fewer. Leave it blank to generate one.";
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

        var definitions = ReadDefinitions(SelectedCategory?.AttributeDefinitionsJson ?? "[]");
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

            if (definition.Options is { Count: > 0 } options &&
                !string.IsNullOrWhiteSpace(field?.Value) &&
                !options.Contains(field.Value, StringComparer.OrdinalIgnoreCase))
            {
                message = $"Select a listed {definition.Name} option.";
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
            var field = new ProductAttributeFieldViewModel(definition.Name, definition.DataType,
                value, definition.IsRequired, definition.Options);
            field.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasUnsavedChanges));
            AttributeFields.Add(field);
        }

        OnPropertyChanged(nameof(AttributeFields));
        OnPropertyChanged(nameof(HasAttributeFields));
    }

    private void ApplyFilters()
    {
        var search = SearchText.Trim();
        var result = Products.Where(row =>
            (SelectedFilter switch
            {
                "Active items" => row.IsActive,
                "Low stock" => row.IsLowStock,
                "Out of stock" => row.IsActive && row.StockOnHand <= 0,
                "Archived" => !row.IsActive,
                _ => true
            }) &&
            (search.Length == 0 || row.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             row.Sku.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             row.CategoryName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             row.AttributesSummary.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             (row.Barcode?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))).ToList();

        synchronizingSelection = true;
        FilteredProducts.Clear();
        foreach (var product in result) FilteredProducts.Add(product);
        SelectedStockItem = result.FirstOrDefault(row => row.Id == editingProductId);
        synchronizingSelection = false;
        OnPropertyChanged(nameof(HasNoProducts));
        OnPropertyChanged(nameof(ProductListSummary));
    }

    private void ResetProductForm()
    {
        loadingForm = true;
        editingProductId = null;
        IsEditing = false;
        SelectRowInList(null);
        ProductName = string.Empty;
        Sku = string.Empty;
        Barcode = string.Empty;
        Description = string.Empty;
        ProductImage = new ProductImageViewModel();
        BaseUnitCode = "each";
        HsnSac = string.Empty;
        GstRatePercent = 0;
        PurchasePrice = 0;
        SellingPrice = 0;
        ReorderLevel = 0;
        OpeningStock = 0;
        SelectedCategory = FindGeneralCategory();
        LoadCategoryAttributes(SelectedCategory, null);
        StockAdjustmentQuantity = 0;
        StockAdjustmentNote = string.Empty;
        UpdateEditedStock();
        loadingForm = false;
        MarkFormSaved();
        CancelProductNavigation();
    }

    private string SerializeAttributeValues() => JsonSerializer.Serialize(AttributeFields
        .ToDictionary(field => field.Name, field => field.Value, StringComparer.OrdinalIgnoreCase));

    private string CaptureFormState() => JsonSerializer.Serialize(new
    {
        ProductName, Sku, Barcode, Description, BaseUnitCode, HsnSac, GstRatePercent,
        PurchasePrice, SellingPrice, ReorderLevel, OpeningStock, CategoryId = SelectedCategory?.Id,
        Attributes = SerializeAttributeValues()
    });

    private void MarkFormSaved()
    {
        formBaseline = CaptureFormState();
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private void ClearMessages()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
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
        ProductAttributeDefinitions.Format(ReadDefinitions(json));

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
