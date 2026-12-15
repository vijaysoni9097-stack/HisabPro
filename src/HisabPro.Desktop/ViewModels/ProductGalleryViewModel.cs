using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record GalleryCategory(int Id, string Name)
{
    public override string ToString() => Name;
}

// Deliberately contains only customer-facing catalog information.
public partial class GalleryProduct : ObservableObject
{
    public int Id { get; init; }
    public int CategoryId { get; init; }
    public required string Name { get; init; }
    public required string Sku { get; init; }
    public required string Category { get; init; }
    public required string Unit { get; init; }
    public string Description { get; init; } = string.Empty;
    public string Attributes { get; init; } = string.Empty;
    public decimal SellingPrice { get; init; }
    public bool InStock { get; init; }
    public bool HasPhoto { get; init; }
    public string Price => SellingPrice > 0
        ? "₹" + SellingPrice.ToString("#,##0.00##", System.Globalization.CultureInfo.GetCultureInfo("en-IN"))
        : "Ask for price";
    public string PriceUnit => SellingPrice > 0 ? $"per {Unit}" : string.Empty;
    public string Availability => InStock ? "In stock" : "Currently unavailable";
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "H" : Name.Trim()[..1].ToUpperInvariant();
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasAttributes => !string.IsNullOrWhiteSpace(Attributes);
    [ObservableProperty] private byte[]? imageData;
}

public partial class ProductGalleryViewModel : ObservableObject
{
    public const int PageSize = 24;
    private readonly Func<HisabProDbContext> createDatabase;
    private List<GalleryProduct> products = [];
    private List<GalleryProduct> filtered = [];
    private int pageIndex;
    private int imageVersion;
    private bool loading;

    public ProductGalleryViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public ProductGalleryViewModel(Func<HisabProDbContext> createDatabase) => this.createDatabase = createDatabase;

    public IReadOnlyList<GalleryCategory> Categories { get; private set; } = [new(0, "All categories")];
    public IReadOnlyList<GalleryProduct> VisibleProducts { get; private set; } = [];
    public string[] SortOptions { get; } = ["Name A–Z", "Price: low to high", "Price: high to low"];
    public Task ImageLoadTask { get; private set; } = Task.CompletedTask;
    public bool HasProducts => VisibleProducts.Count > 0;
    public bool IsEmpty => !IsBusy && !HasProducts;
    public bool HasError => ErrorMessage.Length > 0;
    public bool HasSelection => SelectedProduct is not null;
    public bool SupportsRoomVisualizer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    public IReadOnlyList<GalleryProduct> VisualizerProducts => products;
    public async Task<byte[]?> GetVisualizerProductImageAsync(GalleryProduct product)
    {
        if (product.ImageData is { } image) return image;
        return await Task.Run(async () =>
        {
            await using var database = createDatabase();
            return await database.ProductImages.AsNoTracking().Where(p => p.ProductId == product.Id).Select(p => p.Data).SingleOrDefaultAsync();
        });
    }
    public bool HasMultiplePages => filtered.Count > PageSize;
    public bool CanPreviousPage => pageIndex > 0;
    public bool CanNextPage => (pageIndex + 1) * PageSize < filtered.Count;
    public bool CanPreviousProduct => SelectedProduct is { } item && filtered.IndexOf(item) > 0;
    public bool CanNextProduct => SelectedProduct is { } item && filtered.IndexOf(item) < filtered.Count - 1;
    public string PageLabel => $"Page {pageIndex + 1} of {Math.Max(1, (filtered.Count + PageSize - 1) / PageSize)}";
    public string ResultSummary => filtered.Count == 1 ? "1 product" : $"{filtered.Count} products";
    public string SelectionPosition => SelectedProduct is { } item ? $"{filtered.IndexOf(item) + 1} of {filtered.Count}" : string.Empty;
    public string EmptyTitle => products.Count == 0 ? "Your collection starts here" : "No matching products";
    public string EmptyDescription => products.Count == 0
        ? "Add products and photos in Products & stock, then refresh your gallery."
        : "Try a different search or category, or clear the filters to see your collection.";

    [ObservableProperty] private string businessName = "Our collection";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private GalleryCategory? selectedCategory;
    [ObservableProperty] private string selectedSort = "Name A–Z";
    [ObservableProperty] private bool inStockOnly;
    [ObservableProperty] private bool photosOnly;
    [ObservableProperty] private bool showPrices = true;
    [ObservableProperty] private bool isShowcase;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private GalleryProduct? selectedProduct;

    partial void OnSearchTextChanged(string value) => ApplyFilters();
    partial void OnSelectedCategoryChanged(GalleryCategory? value) => ApplyFilters();
    partial void OnSelectedSortChanged(string value) => ApplyFilters();
    partial void OnInStockOnlyChanged(bool value) => ApplyFilters();
    partial void OnPhotosOnlyChanged(bool value) => ApplyFilters();
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnSelectedProductChanged(GalleryProduct? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionPosition));
        OnPropertyChanged(nameof(CanPreviousProduct));
        OnPropertyChanged(nameof(CanNextProduct));
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            var snapshot = await Task.Run(async () =>
            {
                await using var database = createDatabase();
                var business = await database.BusinessConfigurations.AsNoTracking().FirstOrDefaultAsync();
                // Image bytes are fetched separately for the current page only.
                var catalog = await database.Products.AsNoTracking().Where(p => p.IsActive)
                    .Select(p => new
                    {
                        p.Id, p.CategoryId, p.Name, p.Sku, Category = p.Category!.Name,
                        p.BaseUnitCode, p.Description, p.AttributesJson, p.SellingPrice,
                        HasPhoto = database.ProductImages.Any(image => image.ProductId == p.Id),
                        Quantity = p.StockMovements.Sum(m =>
                            m.Type == StockMovementType.Sale || m.Type == StockMovementType.PurchaseReturn ||
                            m.Type == StockMovementType.TransferOut || m.Type == StockMovementType.Damage
                                ? (m.QuantityInBaseUnit < 0 ? m.QuantityInBaseUnit : -m.QuantityInBaseUnit)
                                : m.Type == StockMovementType.Adjustment ? m.QuantityInBaseUnit
                                : (m.QuantityInBaseUnit < 0 ? -m.QuantityInBaseUnit : m.QuantityInBaseUnit))
                    }).ToListAsync();
                return (Business: business, Products: catalog.Select(p => new GalleryProduct
                {
                    Id = p.Id, CategoryId = p.CategoryId, Name = p.Name, Sku = p.Sku,
                    Category = p.Category, Unit = p.BaseUnitCode, Description = p.Description ?? string.Empty,
                    Attributes = FormatAttributes(p.AttributesJson), SellingPrice = p.SellingPrice,
                    InStock = p.Quantity > 0, HasPhoto = p.HasPhoto
                }).ToList());
            });
            var categoryId = SelectedCategory?.Id ?? 0;
            loading = true;
            products = snapshot.Products;
            BusinessName = !string.IsNullOrWhiteSpace(snapshot.Business?.TradeName) ? snapshot.Business.TradeName
                : !string.IsNullOrWhiteSpace(snapshot.Business?.BusinessName) ? snapshot.Business.BusinessName : "Our collection";
            Categories = new[] { new GalleryCategory(0, "All categories") }.Concat(products
                .Select(p => new GalleryCategory(p.CategoryId, p.Category)).DistinctBy(c => c.Id)
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)).ToList();
            OnPropertyChanged(nameof(Categories));
            SelectedCategory = Categories.FirstOrDefault(c => c.Id == categoryId) ?? Categories[0];
            loading = false;
            ApplyFilters();
            await ImageLoadTask;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ErrorMessage = "Could not refresh the collection. Check your business connection and try Refresh again.";
        }
        finally { loading = false; IsBusy = false; }
    }

    private static string FormatAttributes(string json)
    {
        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            return values is null ? string.Empty : string.Join(" · ", values
                .Where(p => p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                .Where(p => !string.IsNullOrWhiteSpace(p.Value.ToString()))
                .Select(p => $"{p.Key}: {p.Value}"));
        }
        catch (JsonException) { return string.Empty; }
    }

    private void ApplyFilters()
    {
        if (loading) return;
        var search = SearchText.Trim();
        var query = products.Where(p =>
            (SelectedCategory is null || SelectedCategory.Id == 0 || p.CategoryId == SelectedCategory.Id) &&
            (!InStockOnly || p.InStock) && (!PhotosOnly || p.HasPhoto) &&
            (search.Length == 0 || new[] { p.Name, p.Sku, p.Category, p.Description, p.Attributes }
                .Any(value => value.Contains(search, StringComparison.CurrentCultureIgnoreCase))));
        filtered = (SelectedSort switch
        {
            "Price: low to high" => query.OrderBy(p => p.SellingPrice <= 0).ThenBy(p => p.SellingPrice).ThenBy(p => p.Name),
            "Price: high to low" => query.OrderBy(p => p.SellingPrice <= 0).ThenByDescending(p => p.SellingPrice).ThenBy(p => p.Name),
            _ => query.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Sku)
        }).ToList();
        SelectedProduct = null;
        pageIndex = 0;
        BuildPage();
    }

    private void BuildPage()
    {
        // Release image data from previous pages to bound gallery memory usage.
        foreach (var item in VisibleProducts) item.ImageData = null;
        VisibleProducts = filtered.Skip(pageIndex * PageSize).Take(PageSize).ToList();
        foreach (var property in new[] { nameof(VisibleProducts), nameof(HasProducts), nameof(IsEmpty),
            nameof(HasMultiplePages), nameof(CanPreviousPage), nameof(CanNextPage), nameof(PageLabel),
            nameof(ResultSummary), nameof(EmptyTitle), nameof(EmptyDescription) }) OnPropertyChanged(property);
        var previousImageLoad = ImageLoadTask;
        ImageLoadTask = LoadPageImagesAsync(++imageVersion, VisibleProducts, previousImageLoad);
    }

    private async Task LoadPageImagesAsync(int version, IReadOnlyList<GalleryProduct> page, Task previousImageLoad)
    {
        // Filter changes can request the same page repeatedly. Keep database reads
        // serialized so stale requests cannot outlive the current ImageLoadTask.
        await previousImageLoad;
        if (version != imageVersion) return;

        var ids = page.Where(p => p.HasPhoto).Select(p => p.Id).ToArray();
        if (ids.Length == 0) return;
        try
        {
            // A page of 24 photos can exceed the paired database's 1 MB response
            // limit. Fetch each bounded image separately, on desktop and phone.
            foreach (var id in ids)
            {
                if (version != imageVersion) return;
                var image = await Task.Run(async () =>
                {
                    await using var database = createDatabase();
                    return await database.ProductImages.AsNoTracking().Where(image => image.ProductId == id)
                        .Select(image => image.Data).SingleOrDefaultAsync();
                });
                if (version != imageVersion) return;
                page.First(item => item.Id == id).ImageData = image;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (version == imageVersion) ErrorMessage = "Some photos could not be loaded. Try Refresh again.";
        }
    }

    [RelayCommand] private void ClearFilters()
    {
        loading = true;
        SearchText = string.Empty;
        SelectedCategory = Categories[0];
        InStockOnly = false;
        PhotosOnly = false;
        SelectedSort = SortOptions[0];
        loading = false;
        ApplyFilters();
    }
    [RelayCommand] private void PreviousPage() { if (CanPreviousPage) { pageIndex--; BuildPage(); } }
    [RelayCommand] private void NextPage() { if (CanNextPage) { pageIndex++; BuildPage(); } }
    [RelayCommand] private void OpenProduct(GalleryProduct? product) { if (product is not null && filtered.Contains(product)) SelectedProduct = product; }
    [RelayCommand] private void CloseProduct() => SelectedProduct = null;
    [RelayCommand] private void PreviousProduct() { if (CanPreviousProduct) MoveProduct(-1); }
    [RelayCommand] private void NextProduct() { if (CanNextProduct) MoveProduct(1); }
    private void MoveProduct(int direction)
    {
        var index = filtered.IndexOf(SelectedProduct!) + direction;
        SelectedProduct = filtered[index];
        if (pageIndex != index / PageSize) { pageIndex = index / PageSize; BuildPage(); }
    }
    [RelayCommand] private void StartShowcase() => IsShowcase = true;
    [RelayCommand] public void EndShowcase() { SelectedProduct = null; IsShowcase = false; }
    [RelayCommand] private void Escape() { if (HasSelection) CloseProduct(); else EndShowcase(); }
}
