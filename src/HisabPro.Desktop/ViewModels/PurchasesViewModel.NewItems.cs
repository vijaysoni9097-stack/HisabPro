using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public partial class PurchaseLineViewModel
{
    [ObservableProperty] private bool isNewProduct;
    [ObservableProperty] private string newItemSku = string.Empty;
    [ObservableProperty] private decimal sellingPrice;
    [ObservableProperty] private PurchaseProductOption? suggestedProduct;
    public ProductImageViewModel ProductImage { get; } = new();
    public System.Windows.Input.ICommand UseExistingProductCommand { get; set; } = null!;
    public bool HasExistingItemSuggestion => SuggestedProduct is not null;
    public string ExistingItemSuggestion => SuggestedProduct is { } product
        ? $"Already in your products: {product.DisplayName}" : string.Empty;
    public string StockEffectLabel => IsNewProduct ? "New item · added to Products & stock when saved"
        : IsCatalogItem ? "Stock item · received quantity will be added to stock"
        : "Freight / service · does not change stock";
    partial void OnIsNewProductChanged(bool value)
    {
        OnPropertyChanged(nameof(StockEffectLabel));
        onChanged(this);
    }
    partial void OnNewItemSkuChanged(string value) => onChanged(this);
    partial void OnSuggestedProductChanged(PurchaseProductOption? value)
    {
        OnPropertyChanged(nameof(HasExistingItemSuggestion));
        OnPropertyChanged(nameof(ExistingItemSuggestion));
    }
}

public partial class PurchasesViewModel
{
    [RelayCommand]
    private void AddNewItem()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        var line = new PurchaseLineViewModel(OnLineChanged) { IsNewProduct = true };
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        line.UseExistingProductCommand = new RelayCommand(() => UseExistingItem(line));
        Lines.Add(line);
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
    }

    private void UpdateExistingItemSuggestion(PurchaseLineViewModel line)
    {
        line.SuggestedProduct = line.IsNewProduct ? Products.FirstOrDefault(product =>
            SameText(product.UnitCode, line.UnitCode) &&
            (!string.IsNullOrWhiteSpace(line.NewItemSku) ? SameText(product.Sku, line.NewItemSku)
                : SameText(product.Name, line.ItemName))) : null;
    }

    private void UseExistingItem(PurchaseLineViewModel line)
    {
        if (!Lines.Contains(line) || line.SuggestedProduct is not { } product) return;
        // Preserve the supplier's quantity, price, discount and tax already entered on the bill.
        line.IsNewProduct = false;
        line.ProductId = product.Id;
        WirePurchaseHistory(line);
        line.ItemName = product.Name;
        line.UnitCode = product.UnitCode;
        line.HsnSac ??= product.HsnSac;
        ErrorMessage = string.Empty;
        Recalculate();
    }

    private async Task<Dictionary<PurchaseLineViewModel, Product>?> PrepareNewProductsAsync(HisabProDbContext database)
    {
        var newLines = Lines.Where(line => line.IsNewProduct).ToList();
        var result = new Dictionary<PurchaseLineViewModel, Product>();
        if (newLines.Count == 0) return result;

        // Include archived products so an old code cannot silently become a different item.
        var existing = await database.Products.AsNoTracking().ToListAsync();
        var usedCodes = existing.Select(product => product.Sku.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var line in newLines.Where(line => !string.IsNullOrWhiteSpace(line.NewItemSku)))
        {
            if (!usedCodes.Add(line.NewItemSku.Trim()))
            {
                ErrorMessage = $"Item code {line.NewItemSku.Trim()} is already used. Choose the existing item (reactivate it in Products & stock if archived), or enter a different code.";
                return null;
            }
        }
        foreach (var line in newLines.Where(line => string.IsNullOrWhiteSpace(line.NewItemSku)))
        {
            var duplicate = existing.FirstOrDefault(product => SameText(product.Name, line.ItemName) && SameText(product.BaseUnitCode, line.UnitCode));
            if (duplicate is not null)
            {
                ErrorMessage = $"{line.ItemName.Trim()} already exists as {duplicate.Sku}. Use the existing item (reactivate it if archived). For a different item with the same name, enter a different item code under Item details.";
                return null;
            }
            if (newLines.Any(other => other != line && SameText(other.ItemName, line.ItemName) && SameText(other.UnitCode, line.UnitCode)))
            {
                ErrorMessage = $"{line.ItemName.Trim()} is added more than once as a new item. Combine its quantity on one line, or give different items their own codes under Item details.";
                return null;
            }
        }

        var general = await database.ProductCategories.FirstOrDefaultAsync(category => category.Name.ToLower() == "general");
        if (general is null)
        {
            general = new ProductCategory { Name = "General" };
            database.ProductCategories.Add(general);
        }
        var nextNumber = existing.Select(product => product.Id).DefaultIfEmpty().Max() + 1;
        foreach (var line in newLines)
        {
            var code = line.NewItemSku.Trim();
            if (code.Length == 0)
            {
                do { code = $"ITEM-{nextNumber++:D4}"; } while (!usedCodes.Add(code));
            }
            var product = new Product
            {
                Category = general, Name = line.ItemName.Trim(), Sku = code,
                BaseUnitCode = line.UnitCode.Trim(), HsnSac = EmptyToNull(line.HsnSac),
                PurchasePrice = line.UnitPrice, GstRatePercent = line.GstRatePercent,
                SellingPrice = line.SellingPrice
            };
            database.Products.Add(product);
            if (line.ProductImage.Data is { } imageData)
            {
                database.ProductImages.Add(new ProductImage { Product = product, Data = imageData });
            }
            result.Add(line, product);
        }
        return result;
    }

    private static bool SameText(string left, string right) => string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}
