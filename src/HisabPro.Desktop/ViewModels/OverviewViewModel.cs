using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record OverviewActivityRow(
    DateTime OccurredAtUtc,
    string DocumentType,
    string Reference,
    string PartyName,
    decimal Total,
    decimal Balance)
{
    public string DateLabel => OccurredAtUtc.ToLocalTime().ToString("dd MMM");
}

public sealed record OverviewStockAlert(
    string ProductName,
    string Sku,
    string UnitCode,
    decimal QuantityOnHand,
    decimal ReorderLevel)
{
    public string QuantityLabel => $"{QuantityOnHand:N2} {UnitCode}";
}

public partial class OverviewViewModel : ObservableObject
{
    private readonly Func<string, Task> navigateAsync;

    public OverviewViewModel(Func<string, Task> navigateAsync) => this.navigateAsync = navigateAsync;

    [ObservableProperty]
    private string businessName = "Your business";

    [ObservableProperty]
    private string periodLabel = string.Empty;

    [ObservableProperty]
    private decimal salesTotal;

    [ObservableProperty]
    private decimal receivables;

    [ObservableProperty]
    private decimal purchaseTotal;

    [ObservableProperty]
    private decimal payables;

    [ObservableProperty]
    private int activeProductCount;

    [ObservableProperty]
    private int lowStockCount;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public ObservableCollection<OverviewActivityRow> RecentActivity { get; } = [];
    public ObservableCollection<OverviewStockAlert> LowStockProducts { get; } = [];
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public bool HasRecentActivity => RecentActivity.Count > 0;
    public bool HasLowStockProducts => LowStockProducts.Count > 0;
    public string Greeting => DateTime.Now.Hour switch
    {
        < 12 => "Good morning",
        < 17 => "Good afternoon",
        _ => "Good evening"
    };

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var settings = await database.BusinessConfigurations
                .AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == 1);
            BusinessName = !string.IsNullOrWhiteSpace(settings?.TradeName)
                ? settings.TradeName
                : !string.IsNullOrWhiteSpace(settings?.BusinessName)
                    ? settings.BusinessName
                    : "Your business";

            var today = DateTime.Today;
            var startMonth = settings?.FinancialYearStartMonth ?? 4;
            var localStart = today.Month >= startMonth
                ? new DateTime(today.Year, startMonth, 1)
                : new DateTime(today.Year - 1, startMonth, 1);
            var startUtc = DateTime.SpecifyKind(localStart, DateTimeKind.Local).ToUniversalTime();
            var endUtc = DateTime.SpecifyKind(localStart.AddYears(1), DateTimeKind.Local).ToUniversalTime();
            PeriodLabel = $"Financial year · {localStart:dd MMM yyyy} – {localStart.AddYears(1).AddDays(-1):dd MMM yyyy}";

            var sales = await database.SalesInvoices
                .AsNoTracking()
                .Where(invoice => invoice.IssuedAtUtc >= startUtc && invoice.IssuedAtUtc < endUtc)
                .OrderByDescending(invoice => invoice.IssuedAtUtc)
                .Select(invoice => new
                {
                    invoice.IssuedAtUtc,
                    invoice.InvoiceNumber,
                    invoice.CustomerName,
                    invoice.GrandTotal,
                    invoice.AmountPaid
                })
                .ToListAsync();
            var purchases = await database.PurchaseInvoices
                .AsNoTracking()
                .Where(invoice => invoice.PurchasedAtUtc >= startUtc && invoice.PurchasedAtUtc < endUtc)
                .OrderByDescending(invoice => invoice.PurchasedAtUtc)
                .Select(invoice => new
                {
                    invoice.PurchasedAtUtc,
                    invoice.PurchaseNumber,
                    invoice.SupplierName,
                    invoice.GrandTotal,
                    invoice.AmountPaid
                })
                .ToListAsync();

            SalesTotal = sales.Sum(invoice => invoice.GrandTotal);
            Receivables = sales.Sum(invoice => Math.Max(0, invoice.GrandTotal - invoice.AmountPaid));
            PurchaseTotal = purchases.Sum(invoice => invoice.GrandTotal);
            Payables = purchases.Sum(invoice => Math.Max(0, invoice.GrandTotal - invoice.AmountPaid));

            var products = await database.Products
                .AsNoTracking()
                .Where(product => product.IsActive)
                .OrderBy(product => product.Name)
                .Select(product => new
                {
                    product.Id,
                    product.Name,
                    product.Sku,
                    product.BaseUnitCode,
                    product.ReorderLevel
                })
                .ToListAsync();
            var movements = await database.StockMovements
                .AsNoTracking()
                .ToListAsync();
            var balances = movements
                .GroupBy(movement => movement.ProductId)
                .ToDictionary(group => group.Key, group => StockBalance.Calculate(group));

            ActiveProductCount = products.Count;
            var lowStock = products
                .Select(product => new OverviewStockAlert(
                    product.Name,
                    product.Sku,
                    product.BaseUnitCode,
                    balances.GetValueOrDefault(product.Id),
                    product.ReorderLevel))
                .Where(product => product.ReorderLevel > 0 && product.QuantityOnHand <= product.ReorderLevel)
                .OrderBy(product => product.QuantityOnHand - product.ReorderLevel)
                .ThenBy(product => product.ProductName)
                .ToList();
            LowStockProducts.Clear();
            foreach (var product in lowStock.Take(8))
            {
                LowStockProducts.Add(product);
            }
            LowStockCount = lowStock.Count;

            var activity = sales.Select(invoice => new OverviewActivityRow(
                    invoice.IssuedAtUtc,
                    "Sale",
                    invoice.InvoiceNumber,
                    invoice.CustomerName,
                    invoice.GrandTotal,
                    Math.Max(0, invoice.GrandTotal - invoice.AmountPaid)))
                .Concat(purchases.Select(invoice => new OverviewActivityRow(
                    invoice.PurchasedAtUtc,
                    "Purchase",
                    invoice.PurchaseNumber,
                    invoice.SupplierName,
                    invoice.GrandTotal,
                    Math.Max(0, invoice.GrandTotal - invoice.AmountPaid))))
                .OrderByDescending(row => row.OccurredAtUtc)
                .Take(8)
                .ToList();
            RecentActivity.Clear();
            foreach (var row in activity)
            {
                RecentActivity.Add(row);
            }

            OnPropertyChanged(nameof(HasRecentActivity));
            OnPropertyChanged(nameof(HasLowStockProducts));
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load the business overview from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load the business overview: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadAsync();
        if (!HasError)
        {
            StatusMessage = "Overview refreshed.";
        }
    }

    [RelayCommand]
    private async Task CreateSaleAsync() => await navigateAsync("Sales & billing");

    [RelayCommand]
    private async Task RecordPurchaseAsync() => await navigateAsync("Purchases");

    [RelayCommand]
    private async Task ManageProductsAsync() => await navigateAsync("Products & stock");

    [RelayCommand]
    private async Task ManagePartiesAsync() => await navigateAsync("Customers & suppliers");

    [RelayCommand]
    private async Task OpenReportsAsync() => await navigateAsync("Accounts & reports");
}
