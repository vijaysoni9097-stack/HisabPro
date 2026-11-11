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
