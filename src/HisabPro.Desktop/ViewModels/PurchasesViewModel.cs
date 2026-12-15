using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record PurchaseProductOption(
    int Id,
    string Name,
    string Sku,
    string UnitCode,
    string? HsnSac,
    decimal PurchasePrice,
    decimal GstRatePercent)
{
    public string DisplayName => $"{Name} · {Sku}";
}

public sealed record PurchaseSupplierOption(
    int Id,
    string FirmName,
    string? Gstin,
    string? StateCode)
{
    public string DisplayName => Gstin is null ? FirmName : $"{FirmName} · {Gstin}";
}

public sealed record RecentPurchaseRow(
    string PurchaseNumber,
    string SupplierName,
    string SupplierInvoiceNumber,
    DateTime PurchasedAtUtc,
    decimal GrandTotal,
    decimal AmountPaid)
{
    public int Id { get; init; }
    public System.Windows.Input.ICommand OpenCommand { get; init; } = null!;
    public string DateLabel => PurchasedAtUtc.ToLocalTime().ToString("dd MMM yyyy");
    public decimal Adjustment { get; init; }
    public decimal BalanceDue => GrandTotal - AmountPaid + Adjustment;
}

public partial class PurchaseLineViewModel : ObservableObject
{
    private readonly Action<PurchaseLineViewModel> onChanged;
    public IReadOnlyList<decimal> GstRateOptions => GstRateChoices.All;

    public PurchaseLineViewModel(Action<PurchaseLineViewModel> onChanged) => this.onChanged = onChanged;

    [ObservableProperty]
    private int? productId;

    [ObservableProperty]
    private string itemName = string.Empty;

    [ObservableProperty]
    private string unitCode = "each";

    [ObservableProperty]
    private string? hsnSac;

    [ObservableProperty]
    private decimal quantity = 1m;

    [ObservableProperty]
    private decimal unitPrice;

    [ObservableProperty]
    private decimal discountPercent;

    [ObservableProperty]
    private decimal gstRatePercent;

    [ObservableProperty]
    private decimal taxableAmount;

    [ObservableProperty]
    private decimal cgstAmount;

    [ObservableProperty]
    private decimal sgstAmount;

    [ObservableProperty]
    private decimal igstAmount;

    [ObservableProperty]
    private decimal lineTotal;

    public System.Windows.Input.ICommand RemoveCommand { get; set; } = null!;
    [ObservableProperty] private System.Windows.Input.ICommand? openPurchaseHistoryCommand;
    public bool IsCatalogItem => ProductId.HasValue;

    partial void OnProductIdChanged(int? value)
    {
        OnPropertyChanged(nameof(IsCatalogItem));
        OnPropertyChanged(nameof(StockEffectLabel));
        onChanged(this);
    }
    partial void OnItemNameChanged(string value) => onChanged(this);
    partial void OnUnitCodeChanged(string value) => onChanged(this);
    partial void OnHsnSacChanged(string? value) => onChanged(this);
    partial void OnQuantityChanged(decimal value) => onChanged(this);
    partial void OnUnitPriceChanged(decimal value) => onChanged(this);
    partial void OnDiscountPercentChanged(decimal value) => onChanged(this);
    partial void OnGstRatePercentChanged(decimal value) => onChanged(this);

    public void UpdateAmounts(GstLineAmounts amounts)
    {
        TaxableAmount = amounts.TaxableAmount;
        CgstAmount = amounts.CgstAmount;
        SgstAmount = amounts.SgstAmount;
        IgstAmount = amounts.IgstAmount;
        LineTotal = amounts.TotalAmount;
    }

    public static PurchaseLineViewModel FromProduct(
        PurchaseProductOption product,
        Action<PurchaseLineViewModel> onChanged) =>
        new(onChanged)
        {
            ProductId = product.Id,
            ItemName = product.Name,
            UnitCode = product.UnitCode,
            HsnSac = product.HsnSac,
            UnitPrice = product.PurchasePrice,
            GstRatePercent = product.GstRatePercent
        };

    public static PurchaseLineViewModel CreateManualLine(Action<PurchaseLineViewModel> onChanged) =>
        new(onChanged)
        {
            ItemName = "Freight / handling",
            UnitCode = "charge"
        };
}

public partial class PurchasesViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private readonly Func<bool> canWrite;
    public PurchasesViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public PurchasesViewModel(Func<HisabProDbContext> createDatabase, Func<bool>? canWrite = null)
    {
        this.createDatabase = createDatabase;
        this.canWrite = canWrite ?? (() => LicenseRuntime.CanWrite);
        SupplierNotes = new SupplierNotesViewModel(createDatabase, canWrite);
        HistoryBrowser = new PurchaseHistoryBrowserViewModel(createDatabase);
    }
    public SupplierNotesViewModel SupplierNotes { get; }
    public PurchaseHistoryBrowserViewModel HistoryBrowser { get; }
    private IReadOnlyList<RecentPurchaseRow> allPurchases = [];
    [ObservableProperty] private string historySearchText = string.Empty;
    public bool HasRecentPurchases => RecentPurchases.Count > 0;
    public string EmptyHistoryMessage => string.IsNullOrWhiteSpace(HistorySearchText)
        ? "No purchases saved yet." : "No purchases match this supplier or bill number.";
    partial void OnHistorySearchTextChanged(string value) => FilterPurchaseHistory();
    private void FilterPurchaseHistory()
    {
        var search = HistorySearchText.Trim();
        RecentPurchases.Clear();
        foreach (var row in allPurchases.Where(row => search.Length == 0 ||
                     row.PurchaseNumber.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     row.SupplierName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     row.SupplierInvoiceNumber.Contains(search, StringComparison.OrdinalIgnoreCase))) RecentPurchases.Add(row);
        OnPropertyChanged(nameof(HasRecentPurchases));
        OnPropertyChanged(nameof(EmptyHistoryMessage));
    }
    [ObservableProperty] private bool isSupplierNotesTab;
    [ObservableProperty] private bool isHistoryTab;
    [ObservableProperty] private bool isBusy;
    public bool IsInvoicesTab => !IsSupplierNotesTab && !IsHistoryTab;
    public string LineCountLabel => $"{Lines.Count} {(Lines.Count == 1 ? "item" : "items")}";
    partial void OnIsSupplierNotesTabChanged(bool value) => OnPropertyChanged(nameof(IsInvoicesTab));
    partial void OnIsHistoryTabChanged(bool value) => OnPropertyChanged(nameof(IsInvoicesTab));
    [RelayCommand] private async Task ShowHistoryAsync()
    {
        IsSupplierNotesTab = false;
        IsHistoryTab = true;
        await LoadAsync();
    }
    [RelayCommand] private async Task ShowSupplierNotesAsync()
    {
        IsHistoryTab = false;
        IsSupplierNotesTab = true;
        await SupplierNotes.LoadAsync();
    }
    [RelayCommand] private async Task ShowInvoicesAsync()
    {
        IsHistoryTab = false;
        IsSupplierNotesTab = false;
        await LoadAsync();
    }

    private static readonly string[] PaymentModes = ["Cash", "UPI", "Card", "Bank transfer", "Credit"];

    [ObservableProperty]
    private string supplierName = string.Empty;

    [ObservableProperty]
    private string supplierInvoiceNumber = string.Empty;

    [ObservableProperty]
    private string supplierGstin = string.Empty;

    [ObservableProperty]
    private string sellerStateCode = string.Empty;

    [ObservableProperty]
    private string supplierStateCode = string.Empty;

    [ObservableProperty]
    private string purchaseNumberPrefix = "PUR";

    [ObservableProperty]
    private DateTime? purchaseDate = DateTime.Today;

    [ObservableProperty]
    private bool pricesIncludeGst;

    [ObservableProperty]
    private decimal additionalCharges;

    [ObservableProperty]
    private decimal amountPaid;

    [ObservableProperty]
    private string selectedPaymentMode = PaymentModes[0];

    [ObservableProperty]
    private PurchaseProductOption? selectedProduct;

    [ObservableProperty]
    private PurchaseSupplierOption? selectedSupplier;

    [ObservableProperty]
    private decimal taxableTotal;

    [ObservableProperty]
    private decimal discountTotal;

    [ObservableProperty]
    private decimal cgstTotal;

    [ObservableProperty]
    private decimal sgstTotal;

    [ObservableProperty]
    private decimal igstTotal;

    [ObservableProperty]
    private decimal grandTotal;

    [ObservableProperty]
    private decimal totalPurchased;

    [ObservableProperty]
    private decimal totalOutstanding;

    [ObservableProperty]
    private decimal totalSupplierCreditAvailable;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public ObservableCollection<PurchaseLineViewModel> Lines { get; } = [];
    public ObservableCollection<PurchaseProductOption> Products { get; } = [];
    public ObservableCollection<PurchaseSupplierOption> Suppliers { get; } = [];
    public ObservableCollection<string> AvailablePaymentModes { get; } = new(PaymentModes);
    public ObservableCollection<RecentPurchaseRow> RecentPurchases { get; } = [];
    public decimal TotalGst => CgstTotal + SgstTotal + IgstTotal;
    public decimal BalanceDue => GstCalculator.RoundCurrency(GrandTotal - AmountPaid);
    public bool HasNoLines => Lines.Count == 0;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public string GstClassificationHint => !IsStateCode(SellerStateCode) || !IsStateCode(SupplierStateCode)
        ? "Enter the seller and supplier state codes to classify GST."
        : string.Equals(SellerStateCode.Trim(), SupplierStateCode.Trim(), StringComparison.Ordinal)
            ? "Intra-state purchase: CGST + SGST."
            : "Inter-state purchase: IGST.";

    partial void OnSellerStateCodeChanged(string value)
    {
        OnPropertyChanged(nameof(GstClassificationHint));
        Recalculate();
    }

    partial void OnSupplierStateCodeChanged(string value)
    {
        OnPropertyChanged(nameof(GstClassificationHint));
        Recalculate();
    }

    partial void OnPricesIncludeGstChanged(bool value) => Recalculate();
    partial void OnAdditionalChargesChanged(decimal value) => Recalculate();
    partial void OnSelectedSupplierChanged(PurchaseSupplierOption? value)
    {
        if (value is null)
        {
            return;
        }

        SupplierName = value.FirmName;
        SupplierGstin = value.Gstin ?? string.Empty;
        SupplierStateCode = value.StateCode ?? string.Empty;
    }

    partial void OnAmountPaidChanged(decimal value) => OnPropertyChanged(nameof(BalanceDue));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        ErrorMessage = string.Empty;
        try
        {
            await using var database = createDatabase();
            var settings = await database.BusinessConfigurations
                .AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == 1);
            if (settings is not null)
            {
                PurchaseNumberPrefix = settings.PurchaseNumberPrefix;
                if (!string.IsNullOrWhiteSpace(settings.StateCode))
                {
                    SellerStateCode = settings.StateCode;
                }
            }

            var products = await database.Products
                .AsNoTracking()
                .Where(product => product.IsActive)
                .OrderBy(product => product.Name)
                .Select(product => new PurchaseProductOption(
                    product.Id,
                    product.Name,
                    product.Sku,
                    product.BaseUnitCode,
                    product.HsnSac,
                    product.PurchasePrice,
                    product.GstRatePercent))
                .ToListAsync();

            Products.Clear();
            foreach (var product in products)
            {
                Products.Add(product);
            }
            foreach (var line in Lines) UpdateExistingItemSuggestion(line);

            var suppliers = await database.Suppliers
                .AsNoTracking()
                .Where(supplier => supplier.IsActive)
                .OrderBy(supplier => supplier.FirmName)
                .Select(supplier => new PurchaseSupplierOption(
                    supplier.Id,
                    supplier.FirmName,
                    supplier.Gstin,
                    supplier.StateCode))
                .ToListAsync();
            Suppliers.Clear();
            foreach (var supplier in suppliers)
            {
                Suppliers.Add(supplier);
            }

            var purchases = await database.PurchaseInvoices
                .AsNoTracking()
                .OrderByDescending(invoice => invoice.PurchasedAtUtc)
                .ThenByDescending(invoice => invoice.Id)
                .Select(invoice => new RecentPurchaseRow(
                    invoice.PurchaseNumber,
                    invoice.SupplierName,
                    invoice.SupplierInvoiceNumber ?? string.Empty,
                    invoice.PurchasedAtUtc,
                    invoice.GrandTotal,
                    invoice.AmountPaid) { Id = invoice.Id })
                .ToListAsync();

            RecentPurchases.Clear();
            foreach (var purchase in purchases)
            {
                RecentPurchases.Add(purchase);
            }

            var allInvoices = await database.PurchaseInvoices.AsNoTracking().ToListAsync();
            var supplierNotes = await database.SupplierNotes.AsNoTracking().ToListAsync();
            var adjustment = supplierNotes.Sum(note => note.PayableChange);
            TotalPurchased = allInvoices.Sum(invoice => invoice.GrandTotal) + adjustment;
            var supplierBalances = SupplierBalances.Calculate(allInvoices, supplierNotes);
            TotalOutstanding = supplierBalances.Sum(balance => Math.Max(0, balance.Balance));
            TotalSupplierCreditAvailable = supplierBalances.Sum(balance => Math.Max(0, -balance.Balance));
            var adjustmentsByNumber = supplierNotes.GroupBy(note => note.PurchaseInvoiceId)
                .ToDictionary(group => allInvoices.Single(invoice => invoice.Id == group.Key).PurchaseNumber,
                    group => group.Sum(note => note.PayableChange));
            for (var index = 0; index < RecentPurchases.Count; index++)
                RecentPurchases[index] = RecentPurchases[index] with
                { Adjustment = adjustmentsByNumber.GetValueOrDefault(RecentPurchases[index].PurchaseNumber) };
            allPurchases = RecentPurchases.Select(row => row with
            { OpenCommand = new AsyncRelayCommand(() => HistoryBrowser.OpenInvoiceAsync(row.Id)) }).ToList();
            FilterPurchaseHistory();
            if (IsSupplierNotesTab) await SupplierNotes.LoadAsync();
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load purchases from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load purchases: {exception.Message}";
        }
    }

    [RelayCommand]
    private void AddSelectedProduct()
    {
        ErrorMessage = string.Empty;
        if (SelectedProduct is null)
        {
            ErrorMessage = "Select a product from the catalog first.";
            return;
        }

        var line = PurchaseLineViewModel.FromProduct(SelectedProduct, OnLineChanged);
        WirePurchaseHistory(line);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        Lines.Add(line);
        SelectedProduct = null;
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
    }

    [RelayCommand]
    private void AddManualLine()
    {
        ErrorMessage = string.Empty;
        var line = PurchaseLineViewModel.CreateManualLine(OnLineChanged);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        Lines.Add(line);
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
    }

    [RelayCommand]
    private void RemoveLine(PurchaseLineViewModel? line)
    {
        if (line is not null)
        {
            Lines.Remove(line);
            OnPropertyChanged(nameof(HasNoLines));
            Recalculate();
        }
    }

    [RelayCommand]
    private async Task SavePurchaseAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!canWrite())
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (!ValidatePurchase(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        await using var database = createDatabase();
        IsBusy = true;
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var productIds = Lines
                .Where(line => line.ProductId.HasValue)
                .Select(line => line.ProductId!.Value)
                .Distinct()
                .ToArray();
            var products = await database.Products
                .Where(product => productIds.Contains(product.Id) && product.IsActive)
                .ToDictionaryAsync(product => product.Id);
            if (products.Count != productIds.Length)
            {
                ErrorMessage = "One or more selected products are no longer active. Refresh the purchase form and try again.";
                return;
            }

            if (Lines.Any(line => line.IsNewProduct && line.ProductImage.IsBusy))
            {
                ErrorMessage = "Finish choosing product images before saving the purchase.";
                return;
            }
            var newProducts = await PrepareNewProductsAsync(database);
            if (newProducts is null) return;
            // Product IDs are needed by both invoice lines and stock movements. These writes
            // remain in the purchase transaction and roll back if any later step fails.
            if (newProducts.Count > 0) await database.SaveChangesAsync();

            var nextId = (await database.PurchaseInvoices
                .Select(invoice => (int?)invoice.Id)
                .MaxAsync() ?? 0) + 1;
            var purchasedAtUtc = DateTime.SpecifyKind(PurchaseDate!.Value.Date, DateTimeKind.Local).ToUniversalTime();
            var settings = await database.BusinessConfigurations
                .AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == 1);
            var purchaseNumberPrefix = settings?.PurchaseNumberPrefix ?? PurchaseNumberPrefix;
            var purchaseNumber = $"{purchaseNumberPrefix}-{purchasedAtUtc:yyyy}-{nextId:000000}";
            var invoice = new PurchaseInvoice
            {
                PurchaseNumber = purchaseNumber,
                SupplierName = SupplierName.Trim(),
                SupplierInvoiceNumber = EmptyToNull(SupplierInvoiceNumber),
                SupplierGstin = EmptyToNull(SupplierGstin)?.ToUpperInvariant(),
                SellerStateCode = SellerStateCode.Trim(),
                SupplierStateCode = SupplierStateCode.Trim(),
                PricesIncludeGst = PricesIncludeGst,
                PurchasedAtUtc = purchasedAtUtc,
                TaxableAmount = TaxableTotal,
                DiscountAmount = DiscountTotal,
                CgstAmount = CgstTotal,
                SgstAmount = SgstTotal,
                IgstAmount = IgstTotal,
                AdditionalCharges = AdditionalCharges,
                GrandTotal = GrandTotal,
                AmountPaid = AmountPaid,
                PaymentMode = SelectedPaymentMode
            };

            foreach (var line in Lines)
            {
                var product = line.ProductId is int productId ? products[productId] : newProducts.GetValueOrDefault(line);
                if (product is not null && !string.Equals(product.BaseUnitCode, line.UnitCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The unit for {product.Name} has changed. Remove it from this purchase and select it again.");
                invoice.Lines.Add(new PurchaseInvoiceLine
                {
                    ProductId = product?.Id,
                    ItemName = line.ItemName.Trim(),
                    UnitCode = line.UnitCode.Trim(),
                    HsnSac = EmptyToNull(line.HsnSac),
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    DiscountPercent = line.DiscountPercent,
                    GstRatePercent = line.GstRatePercent,
                    TaxableAmount = line.TaxableAmount,
                    CgstAmount = line.CgstAmount,
                    SgstAmount = line.SgstAmount,
                    IgstAmount = line.IgstAmount,
                    LineTotal = line.LineTotal
                });
                if (product is not null)
                {
                    database.StockMovements.Add(new StockMovement
                    {
                        ProductId = product.Id,
                        Type = StockMovementType.Purchase,
                        QuantityInBaseUnit = line.Quantity,
                        BaseUnitCode = line.UnitCode.Trim(),
                        Reference = purchaseNumber,
                        Notes = $"Received from {SupplierName.Trim()}",
                        OccurredAtUtc = purchasedAtUtc
                    });
                    product.PurchasePrice = line.UnitPrice;
                }
            }

            database.PurchaseInvoices.Add(invoice);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();

            StatusMessage = newProducts.Count > 0
                ? $"Purchase {purchaseNumber} saved. {newProducts.Count} new {(newProducts.Count == 1 ? "item added" : "items added")} to Products & stock; received quantities added to stock."
                : $"Purchase {purchaseNumber} recorded and stock updated.";
            ResetForm();
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not record purchase. Check the supplier and selected products. {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not record purchase in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not record purchase: {exception.Message}";
        }
        finally { IsBusy = false; }
    }

    private void ResetForm()
    {
        Lines.Clear();
        OnPropertyChanged(nameof(HasNoLines));
        SupplierName = string.Empty;
        SelectedSupplier = null;
        SupplierInvoiceNumber = string.Empty;
        SupplierGstin = string.Empty;
        PurchaseDate = DateTime.Today;
        AdditionalCharges = 0;
        AmountPaid = 0;
        PricesIncludeGst = false;
        SelectedPaymentMode = PaymentModes[0];
        Recalculate();
    }

    private void OnLineChanged(PurchaseLineViewModel line)
    {
        if (Lines.Contains(line))
        {
            UpdateExistingItemSuggestion(line);
            Recalculate();
        }
    }

    private void Recalculate()
    {
        OnPropertyChanged(nameof(LineCountLabel));
        var isInterstate = IsStateCode(SellerStateCode) &&
                           IsStateCode(SupplierStateCode) &&
                           !string.Equals(SellerStateCode.Trim(), SupplierStateCode.Trim(), StringComparison.Ordinal);
        foreach (var line in Lines)
        {
            if (line.Quantity <= 0 ||
                line.UnitPrice < 0 ||
                line.DiscountPercent is < 0 or > 100 ||
                line.GstRatePercent is < 0 or > 100)
            {
                line.UpdateAmounts(new GstLineAmounts(0, 0, 0, 0, 0, 0, 0));
                continue;
            }

            line.UpdateAmounts(GstCalculator.CalculateLine(
                line.Quantity,
                line.UnitPrice,
                line.DiscountPercent,
                line.GstRatePercent,
                PricesIncludeGst,
                isInterstate));
        }

        TaxableTotal = Lines.Sum(line => line.TaxableAmount);
        DiscountTotal = Lines.Sum(line => GstCalculator.RoundCurrency(
            line.Quantity * line.UnitPrice * line.DiscountPercent / 100m));
        CgstTotal = Lines.Sum(line => line.CgstAmount);
        SgstTotal = Lines.Sum(line => line.SgstAmount);
        IgstTotal = Lines.Sum(line => line.IgstAmount);
        GrandTotal = GstCalculator.RoundCurrency(
            Lines.Sum(line => line.LineTotal) + Math.Max(0, AdditionalCharges));
        OnPropertyChanged(nameof(BalanceDue));
        OnPropertyChanged(nameof(TotalGst));
    }

    private bool ValidatePurchase(out string message)
    {
        if (string.IsNullOrWhiteSpace(SupplierName) || SupplierName.Trim().Length > 200)
        {
            message = "Enter the supplier name (up to 200 characters).";
            return false;
        }

        if (SupplierInvoiceNumber.Trim().Length > 80)
        {
            message = "Supplier invoice number must be 80 characters or fewer.";
            return false;
        }

        if (SupplierGstin.Trim().Length > 15)
        {
            message = "Supplier GSTIN must be 15 characters or fewer.";
            return false;
        }

        if (!IsStateCode(SellerStateCode) || !IsStateCode(SupplierStateCode))
        {
            message = "Enter valid two-digit seller and supplier state codes.";
            return false;
        }

        if (PurchaseDate is null)
        {
            message = "Select the purchase date.";
            return false;
        }

        if (Lines.Count == 0)
        {
            message = "Choose an existing item, add a new item, or add freight or a service to this purchase.";
            return false;
        }

        if (Lines.Any(line =>
                string.IsNullOrWhiteSpace(line.ItemName) ||
                line.ItemName.Trim().Length > 200 ||
                string.IsNullOrWhiteSpace(line.UnitCode) ||
                line.UnitCode.Trim().Length > 24 ||
                line.Quantity <= 0 ||
                line.UnitPrice < 0 ||
                line.DiscountPercent is < 0 or > 100 ||
                line.GstRatePercent is < 0 or > 100))
        {
            message = "Check each purchase line: quantity must be positive, and price, discount, and GST values must be valid.";
            return false;
        }

        if (Lines.Any(line => (line.HsnSac?.Trim().Length ?? 0) > 12 ||
                              (line.IsNewProduct && (line.NewItemSku.Trim().Length > 80 || line.SellingPrice < 0))))
        {
            message = "Item codes must be 80 characters or fewer, HSN / SAC 12 or fewer, and selling prices cannot be negative.";
            return false;
        }

        if (AdditionalCharges < 0 || AmountPaid < 0 || AmountPaid > GrandTotal)
        {
            message = "Additional charges and payment must be zero or greater; payment cannot exceed the purchase total.";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private static bool IsStateCode(string value) =>
        value.Trim().Length == 2 && value.Trim().All(char.IsDigit);

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
