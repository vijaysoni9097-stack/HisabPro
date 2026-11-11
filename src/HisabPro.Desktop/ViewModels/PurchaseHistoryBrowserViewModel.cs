using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public partial class PurchaseHistoryBrowserViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private readonly Stack<object> backStack = new();
    private object? page;
    public object? CurrentPage => page;
    public PurchaseHistoryBrowserViewModel(Func<HisabProDbContext> createDatabase) => this.createDatabase = createDatabase;
    [ObservableProperty] private bool isOpen;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string errorMessage = string.Empty;
    public bool HasError => ErrorMessage.Length > 0;
    public PurchaseInvoiceDetailsViewModel? InvoiceDetails => page as PurchaseInvoiceDetailsViewModel;
    public ProductPurchaseHistoryViewModel? ItemHistory => page as ProductPurchaseHistoryViewModel;
    public bool HasInvoiceDetails => InvoiceDetails is not null;
    public bool HasItemHistory => ItemHistory is not null;
    public string Title => InvoiceDetails?.PurchaseNumber ?? ItemHistory?.ProductName ?? "Purchase details";
    public string Subtitle => InvoiceDetails is { } invoice ? $"{invoice.SupplierName} · {invoice.DateLabel}"
        : ItemHistory is { } item ? $"{item.Sku} · Suppliers & purchase rates" : string.Empty;
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    public async Task OpenInvoiceAsync(int invoiceId)
    {
        if (IsLoading) return;
        await OpenAsync(async database =>
        {
            var invoice = await database.PurchaseInvoices.AsNoTracking().Include(item => item.Lines)
                .SingleOrDefaultAsync(item => item.Id == invoiceId);
            if (invoice is null) throw new InvalidOperationException("This purchase is no longer available. Refresh purchase history and try again.");
            var notes = await database.SupplierNotes.AsNoTracking().Include(note => note.Lines)
                .Where(note => note.PurchaseInvoiceId == invoiceId).OrderBy(note => note.DocumentDateUtc).ThenBy(note => note.Id).ToListAsync();
            return new PurchaseInvoiceDetailsViewModel(invoice, notes,
                id => new AsyncRelayCommand(() => OpenItemAsync(id)));
        });
    }

    [RelayCommand]
    public async Task OpenItemAsync(int productId)
    {
        if (IsLoading) return;
        await OpenAsync(async database =>
        {
            var product = await database.Products.AsNoTracking().SingleOrDefaultAsync(item => item.Id == productId);
            if (product is null) throw new InvalidOperationException("This item is no longer available. Refresh Products & stock and try again.");
            var rows = await (from line in database.PurchaseInvoiceLines.AsNoTracking()
                              join invoice in database.PurchaseInvoices.AsNoTracking() on line.PurchaseInvoiceId equals invoice.Id
                              where line.ProductId == productId
                              orderby invoice.PurchasedAtUtc descending, invoice.Id descending, line.Id descending
                              select new ProductPurchaseRateRow(line.Id, invoice.Id, invoice.PurchaseNumber, invoice.SupplierInvoiceNumber,
                                  invoice.SupplierName, invoice.SupplierGstin, invoice.PurchasedAtUtc, line.ItemName, line.UnitCode,
                                  line.Quantity, line.UnitPrice, line.DiscountPercent, line.GstRatePercent, invoice.PricesIncludeGst,
                                  line.TaxableAmount, line.LineTotal)).ToListAsync();
            var returns = await database.SupplierNoteLines.AsNoTracking()
                .Where(line => line.ProductId == productId && line.SupplierNote!.Kind == SupplierNoteKind.PurchaseReturnDebit)
                .Select(line => new { line.PurchaseInvoiceLineId, line.Quantity }).ToListAsync();
            var returnedByLine = returns.GroupBy(line => line.PurchaseInvoiceLineId)
                .ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
            return new ProductPurchaseHistoryViewModel(product, rows.Select(row => row with
            {
                ReturnedQuantity = returnedByLine.GetValueOrDefault(row.LineId),
                OpenInvoiceCommand = new AsyncRelayCommand(() => OpenInvoiceAsync(row.InvoiceId))
            }).ToList());
        });
    }

    private async Task OpenAsync(Func<HisabProDbContext, Task<object>> load)
    {
        IsOpen = true;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            await using var database = createDatabase();
            var next = await load(database);
            if (page is not null) backStack.Push(page);
            SetPage(next);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            ErrorMessage = exception is SqliteException ? "Could not read purchase history. Please try again." : exception.Message;
        }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    private void Back()
    {
        if (IsLoading) return;
        ErrorMessage = string.Empty;
        if (backStack.TryPop(out var previous)) SetPage(previous);
        else Close();
    }

    [RelayCommand]
    private void Close()
    {
        if (IsLoading) return;
        backStack.Clear();
        SetPage(null);
        ErrorMessage = string.Empty;
        IsOpen = false;
    }

    private void SetPage(object? value)
    {
        page = value;
        foreach (var name in new[] { nameof(CurrentPage), nameof(InvoiceDetails), nameof(ItemHistory), nameof(HasInvoiceDetails), nameof(HasItemHistory), nameof(Title), nameof(Subtitle) })
            OnPropertyChanged(name);
    }
}

public sealed record PurchaseItemDetails(int Id, int? ProductId, string ItemName, string UnitCode, string? HsnSac,
    decimal Quantity, decimal UnitPrice, decimal DiscountPercent, decimal GstRatePercent, decimal TaxableAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount, decimal LineTotal, decimal ReturnedQuantity, ICommand? OpenItemCommand)
{
    public bool CanShowSuppliers => OpenItemCommand is not null;
    public string QuantityAndRate => $"{Quantity:0.####} {UnitCode} × {MoneyText.Rate(UnitPrice)}";
    public string DiscountAndGst => $"Discount {DiscountPercent:0.###}% · GST {GstRatePercent:0.###}%";
    public string HsnLabel => string.IsNullOrWhiteSpace(HsnSac) ? "HSN / SAC not recorded" : $"HSN / SAC {HsnSac}";
    public bool HasReturns => ReturnedQuantity > 0;
    public string ReturnsLabel => $"Returned {ReturnedQuantity:0.####} {UnitCode} against this purchase";
}

public sealed record PurchaseNoteDetails(string NoteNumber, string Kind, string Reference, string Reason,
    DateTime DateUtc, decimal TotalAmount, decimal BalanceChange)
{
    public string DateLabel => DateUtc.ToLocalTime().ToString("dd MMM yyyy");
    public string BalanceEffect => BalanceChange == 0 ? "Already accounted for by the return"
        : BalanceChange < 0 ? $"Reduces amount due by {MoneyText.Format(-BalanceChange)}" : $"Adds {MoneyText.Format(BalanceChange)} to the amount due";
}

public sealed class PurchaseInvoiceDetailsViewModel
{
    public int Id { get; }
    public string PurchaseNumber { get; }
    public string SupplierName { get; }
    public string SupplierInvoiceNumber { get; }
    public string SupplierGstin { get; }
    public string SellerStateCode { get; }
    public string SupplierStateCode { get; }
    public string DateLabel { get; }
    public string PriceBasis { get; }
    public string PaymentMethod { get; }
    public decimal TaxableAmount { get; }
    public decimal DiscountAmount { get; }
    public decimal CgstAmount { get; }
    public decimal SgstAmount { get; }
    public decimal IgstAmount { get; }
    public decimal AdditionalCharges { get; }
    public decimal GrandTotal { get; }
    public decimal AmountPaid { get; }
    public decimal NoteAdjustment { get; }
    public decimal Balance => GrandTotal - AmountPaid + NoteAdjustment;
    public string BalanceLabel => Balance < 0 ? "Supplier credit available" : "Supplier ko dena hai";
    public bool HasNotes => Notes.Count > 0;
    public bool HasItems => Items.Count > 0;
    public IReadOnlyList<PurchaseItemDetails> Items { get; }
    public IReadOnlyList<PurchaseNoteDetails> Notes { get; }
    public PurchaseInvoiceDetailsViewModel(PurchaseInvoice invoice, IReadOnlyList<SupplierNote> notes, Func<int, ICommand> openItem)
    {
        Id = invoice.Id; PurchaseNumber = invoice.PurchaseNumber; SupplierName = invoice.SupplierName;
        SupplierInvoiceNumber = Recorded(invoice.SupplierInvoiceNumber); SupplierGstin = Recorded(invoice.SupplierGstin);
        SellerStateCode = Recorded(invoice.SellerStateCode); SupplierStateCode = Recorded(invoice.SupplierStateCode);
        DateLabel = invoice.PurchasedAtUtc.ToLocalTime().ToString("dd MMM yyyy");
        PriceBasis = invoice.PricesIncludeGst ? "Purchase rates include GST" : "Purchase rates exclude GST";
        PaymentMethod = invoice.PaymentMode == "Credit" ? "Pay later" : invoice.PaymentMode;
        TaxableAmount = invoice.TaxableAmount; DiscountAmount = invoice.DiscountAmount;
        CgstAmount = invoice.CgstAmount; SgstAmount = invoice.SgstAmount; IgstAmount = invoice.IgstAmount;
        AdditionalCharges = invoice.AdditionalCharges; GrandTotal = invoice.GrandTotal; AmountPaid = invoice.AmountPaid;
        NoteAdjustment = notes.Sum(note => note.PayableChange);
        var returns = notes.Where(note => note.Kind == SupplierNoteKind.PurchaseReturnDebit).SelectMany(note => note.Lines)
            .GroupBy(line => line.PurchaseInvoiceLineId).ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        Items = invoice.Lines.OrderBy(line => line.Id).Select(line => new PurchaseItemDetails(line.Id, line.ProductId,
            line.ItemName, line.UnitCode, line.HsnSac, line.Quantity, line.UnitPrice, line.DiscountPercent, line.GstRatePercent,
            line.TaxableAmount, line.CgstAmount, line.SgstAmount, line.IgstAmount, line.LineTotal,
            returns.GetValueOrDefault(line.Id), line.ProductId is int id ? openItem(id) : null)).ToList().AsReadOnly();
        Notes = notes.Select(note => new PurchaseNoteDetails(note.NoteNumber, note.KindLabel,
            Recorded(note.SupplierDocumentNumber), note.Reason, note.DocumentDateUtc, note.TotalAmount, note.PayableChange)).ToList().AsReadOnly();
    }
    private static string Recorded(string? value) => string.IsNullOrWhiteSpace(value) ? "Not recorded" : value;
}

public sealed record ProductPurchaseRateRow(int LineId, int InvoiceId, string PurchaseNumber, string? SupplierInvoiceNumber,
    string SupplierName, string? SupplierGstin, DateTime PurchasedAtUtc, string ItemName, string UnitCode, decimal Quantity,
    decimal UnitPrice, decimal DiscountPercent, decimal GstRatePercent, bool PricesIncludeGst, decimal TaxableAmount, decimal LineTotal)
{
    public decimal ReturnedQuantity { get; init; }
    public ICommand OpenInvoiceCommand { get; init; } = null!;
    public string DateLabel => PurchasedAtUtc.ToLocalTime().ToString("dd MMM yyyy");
    public string RateLabel => $"{MoneyText.Rate(UnitPrice)} / {UnitCode}";
    public string QuantityLabel => $"Purchased {Quantity:0.####} {UnitCode}";
    public string RateBasis => $"{(PricesIncludeGst ? "GST included" : "GST extra")} · GST {GstRatePercent:0.###}% · Discount {DiscountPercent:0.###}%";
    public string NetRateLabel => Quantity > 0 ? $"After discount, before GST: {MoneyText.Rate(TaxableAmount / Quantity)} / {UnitCode}" : "Net rate not recorded";
    public string BillReference => string.IsNullOrWhiteSpace(SupplierInvoiceNumber) ? PurchaseNumber : $"{PurchaseNumber} · Supplier bill {SupplierInvoiceNumber}";
    public bool HasReturns => ReturnedQuantity > 0;
    public string ReturnsLabel => ReturnedQuantity >= Quantity ? "Fully returned" : $"Returned {ReturnedQuantity:0.####} {UnitCode}";
}

public sealed record SupplierPurchaseRateSummary(ProductPurchaseRateRow LatestPurchase, int PurchaseLineCount)
{
    public string SupplierName => LatestPurchase.SupplierName;
    public string SupplierGstin => string.IsNullOrWhiteSpace(LatestPurchase.SupplierGstin) ? "GSTIN not recorded" : LatestPurchase.SupplierGstin;
    public string RateLabel => LatestPurchase.RateLabel;
    public string RateBasis => LatestPurchase.RateBasis;
    public string NetRateLabel => LatestPurchase.NetRateLabel;
    public string LastPurchased => $"Last purchased {LatestPurchase.DateLabel}";
    public ICommand OpenInvoiceCommand => LatestPurchase.OpenInvoiceCommand;
}

public sealed class ProductPurchaseHistoryViewModel
{
    public int ProductId { get; }
    public string ProductName { get; }
    public string Sku { get; }
    public bool IsArchived { get; }
    public IReadOnlyList<ProductPurchaseRateRow> Purchases { get; }
    public IReadOnlyList<SupplierPurchaseRateSummary> Suppliers { get; }
    public bool HasPurchases => Purchases.Count > 0;
    public string Summary => $"{Suppliers.Count} supplier rate {(Suppliers.Count == 1 ? "record" : "records")} · {Purchases.Count} purchase {(Purchases.Count == 1 ? "line" : "lines")}";
    public ProductPurchaseHistoryViewModel(Product product, IReadOnlyList<ProductPurchaseRateRow> rows)
    {
        ProductId = product.Id; ProductName = product.Name; Sku = product.Sku; IsArchived = !product.IsActive;
        Purchases = rows.OrderByDescending(row => row.PurchasedAtUtc).ThenByDescending(row => row.InvoiceId).ThenByDescending(row => row.LineId).ToList().AsReadOnly();
        Suppliers = Purchases.GroupBy(row => (Supplier: string.IsNullOrWhiteSpace(row.SupplierGstin)
                ? "NAME:" + row.SupplierName.Trim().ToUpperInvariant() : "GST:" + row.SupplierGstin.Trim().ToUpperInvariant(),
                Unit: row.UnitCode.Trim().ToUpperInvariant(), row.PricesIncludeGst))
            .Select(group => new SupplierPurchaseRateSummary(group.First(), group.Count()))
            .OrderBy(row => row.SupplierName).ThenBy(row => row.RateLabel).ToList().AsReadOnly();
    }
}
