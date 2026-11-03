using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record AccountActivityRow(
    DateTime OccurredAtUtc,
    string Type,
    string Reference,
    string PartyName,
    decimal Total,
    decimal Paid,
    decimal Balance)
{
    public string DateLabel => OccurredAtUtc.ToLocalTime().ToString("dd MMM yyyy");
}

public sealed record InventoryValuationRow(
    string ProductName,
    string Sku,
    string UnitCode,
    decimal QuantityOnHand,
    decimal LatestPurchasePrice,
    decimal EstimatedValue);

public partial class AccountsReportsViewModel : ObservableObject
{
    private const string ThisMonth = "This month";
    private const string ThisFinancialYear = "This financial year";
    private const string AllTime = "All time";

    [ObservableProperty]
    private string selectedPeriod = ThisFinancialYear;

    [ObservableProperty]
    private decimal salesTotal;

    [ObservableProperty]
    private decimal salesCollected;

    [ObservableProperty]
    private decimal customerReceivables;

    [ObservableProperty]
    private decimal purchaseTotal;

    [ObservableProperty]
    private decimal purchasePaid;

    [ObservableProperty]
    private decimal supplierPayables;

    [ObservableProperty]
    private decimal salesCgst;

    [ObservableProperty]
    private decimal salesSgst;

    [ObservableProperty]
    private decimal salesIgst;

    [ObservableProperty]
    private decimal purchaseCgst;

    [ObservableProperty]
    private decimal purchaseSgst;

    [ObservableProperty]
    private decimal purchaseIgst;

    [ObservableProperty]
    private decimal indicativeNetTax;

    [ObservableProperty]
    private decimal estimatedStockValue;

    [ObservableProperty]
    private int activeStockItems;

    [ObservableProperty]
    private int lowStockItems;

    [ObservableProperty]
    private int salesInvoiceCount;

    [ObservableProperty]
    private int purchaseInvoiceCount;

    [ObservableProperty]
    private string reportPeriodLabel = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public ObservableCollection<string> ReportPeriods { get; } = [ThisMonth, ThisFinancialYear, AllTime];
    public ObservableCollection<AccountActivityRow> RecentActivity { get; } = [];
    public ObservableCollection<InventoryValuationRow> InventoryValuation { get; } = [];
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public bool HasRecentActivity => RecentActivity.Count > 0;
    public bool HasInventory => InventoryValuation.Count > 0;

    partial void OnSelectedPeriodChanged(string value)
    {
        OnPropertyChanged(nameof(ReportPeriodLabel));
        _ = LoadAsync();
    }
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var financialYearStartMonth = await database.BusinessConfigurations
                .AsNoTracking()
                .Where(configuration => configuration.Id == 1)
                .Select(configuration => (int?)configuration.FinancialYearStartMonth)
                .SingleOrDefaultAsync() ?? 4;
            var (startUtc, endUtc) = GetPeriodBounds(
                SelectedPeriod,
                DateTime.Today,
                financialYearStartMonth);
            ReportPeriodLabel = startUtc is null
                ? "All recorded invoices"
                : $"{startUtc.Value.ToLocalTime():dd MMM yyyy} – {endUtc!.Value.AddTicks(-1).ToLocalTime():dd MMM yyyy}";

            var salesQuery = database.SalesInvoices.AsNoTracking();
            var purchasesQuery = database.PurchaseInvoices.AsNoTracking();
            if (startUtc.HasValue && endUtc.HasValue)
            {
                var start = startUtc.Value;
                var end = endUtc.Value;
                salesQuery = salesQuery.Where(invoice => invoice.IssuedAtUtc >= start && invoice.IssuedAtUtc < end);
                purchasesQuery = purchasesQuery.Where(invoice => invoice.PurchasedAtUtc >= start && invoice.PurchasedAtUtc < end);
            }

            var sales = await salesQuery
                .OrderByDescending(invoice => invoice.IssuedAtUtc)
                .ToListAsync();
            var purchases = await purchasesQuery
                .OrderByDescending(invoice => invoice.PurchasedAtUtc)
                .ToListAsync();

            SalesTotal = sales.Sum(invoice => invoice.GrandTotal);
            SalesCollected = sales.Sum(invoice => invoice.AmountPaid);
            CustomerReceivables = sales.Sum(invoice => invoice.GrandTotal - invoice.AmountPaid);
            SalesCgst = sales.Sum(invoice => invoice.CgstAmount);
            SalesSgst = sales.Sum(invoice => invoice.SgstAmount);
            SalesIgst = sales.Sum(invoice => invoice.IgstAmount);
            SalesInvoiceCount = sales.Count;
            PurchaseTotal = purchases.Sum(invoice => invoice.GrandTotal);
            PurchasePaid = purchases.Sum(invoice => invoice.AmountPaid);
            SupplierPayables = purchases.Sum(invoice => invoice.GrandTotal - invoice.AmountPaid);
            PurchaseCgst = purchases.Sum(invoice => invoice.CgstAmount);
            PurchaseSgst = purchases.Sum(invoice => invoice.SgstAmount);
            PurchaseIgst = purchases.Sum(invoice => invoice.IgstAmount);
            PurchaseInvoiceCount = purchases.Count;
            IndicativeNetTax = SalesCgst + SalesSgst + SalesIgst -
                               PurchaseCgst - PurchaseSgst - PurchaseIgst;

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
                    product.PurchasePrice,
                    product.ReorderLevel
                })
                .ToListAsync();

            var movements = await database.StockMovements
                .AsNoTracking()
                .ToListAsync();
            var balancesByProduct = movements
                .GroupBy(movement => movement.ProductId)
                .ToDictionary(group => group.Key, group => StockBalance.Calculate(group));
            var inventoryRows = products.Select(product =>
            {
                var quantity = balancesByProduct.GetValueOrDefault(product.Id);
                return new InventoryValuationRow(
                    product.Name,
                    product.Sku,
                    product.BaseUnitCode,
                    quantity,
                    product.PurchasePrice,
                    quantity * product.PurchasePrice);
            }).ToList();

            ActiveStockItems = inventoryRows.Count(row => row.QuantityOnHand > 0);
            LowStockItems = products.Count(product =>
            {
                var quantity = balancesByProduct.GetValueOrDefault(product.Id);
                return product.ReorderLevel > 0 && quantity <= product.ReorderLevel;
            });
            EstimatedStockValue = inventoryRows.Sum(row => row.EstimatedValue);
            InventoryValuation.Clear();
            foreach (var row in inventoryRows
                         .Where(row => row.QuantityOnHand != 0)
                         .OrderByDescending(row => row.EstimatedValue)
                         .Take(10))
            {
                InventoryValuation.Add(row);
            }

            var activity = sales.Select(invoice => new AccountActivityRow(
                    invoice.IssuedAtUtc,
                    "Sale",
                    invoice.InvoiceNumber,
                    invoice.CustomerName,
                    invoice.GrandTotal,
                    invoice.AmountPaid,
                    invoice.GrandTotal - invoice.AmountPaid))
                .Concat(purchases.Select(invoice => new AccountActivityRow(
                    invoice.PurchasedAtUtc,
                    "Purchase",
                    invoice.PurchaseNumber,
                    invoice.SupplierName,
                    invoice.GrandTotal,
                    invoice.AmountPaid,
                    invoice.GrandTotal - invoice.AmountPaid)))
                .OrderByDescending(row => row.OccurredAtUtc)
                .Take(20)
                .ToList();
            RecentActivity.Clear();
            foreach (var row in activity)
            {
                RecentActivity.Add(row);
            }

            OnPropertyChanged(nameof(HasRecentActivity));
            OnPropertyChanged(nameof(HasInventory));
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load financial reports from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load financial reports: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadAsync();
        if (!HasError)
        {
            StatusMessage = "Reports refreshed from saved invoices and current stock.";
        }
    }

    private static (DateTime? StartUtc, DateTime? EndUtc) GetPeriodBounds(
        string period,
        DateTime today,
        int financialYearStartMonth)
    {
        if (period == AllTime)
        {
            return (null, null);
        }

        var localStart = period == ThisMonth
            ? new DateTime(today.Year, today.Month, 1)
            : today.Month >= financialYearStartMonth
                ? new DateTime(today.Year, financialYearStartMonth, 1)
                : new DateTime(today.Year - 1, financialYearStartMonth, 1);
        var localEnd = period == ThisMonth
            ? localStart.AddMonths(1)
            : localStart.AddYears(1);
        return (
            DateTime.SpecifyKind(localStart, DateTimeKind.Local).ToUniversalTime(),
            DateTime.SpecifyKind(localEnd, DateTimeKind.Local).ToUniversalTime());
    }
}
