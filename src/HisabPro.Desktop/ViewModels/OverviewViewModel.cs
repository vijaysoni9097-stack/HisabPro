using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Purchasing;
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

public sealed record OverviewLineSeries(string Name, string ColorHex, IReadOnlyList<decimal> Values);
public sealed record OverviewLineChartData(IReadOnlyList<string> Labels, IReadOnlyList<OverviewLineSeries> Series);

public sealed partial class OverviewChartMetricOption : ObservableObject
{
    private readonly Action selectionChanged;
    public string Name { get; }
    public string ColorHex { get; }
    public IBrush ColorBrush { get; }

    [ObservableProperty] private bool isSelected;

    public OverviewChartMetricOption(string name, string colorHex, bool selected, Action selectionChanged)
    {
        Name = name;
        ColorHex = colorHex;
        ColorBrush = new SolidColorBrush(Color.Parse(colorHex));
        isSelected = selected;
        this.selectionChanged = selectionChanged;
    }

    partial void OnIsSelectedChanged(bool value) => selectionChanged();
}

public partial class OverviewViewModel : ObservableObject
{
    private readonly Func<string, Task> navigateAsync;
    private readonly Func<HisabProDbContext> createDatabase;
    private bool dateRangeInitialized;
    private bool resetDateRange;
    private IReadOnlyDictionary<string, IReadOnlyList<(DateTime DateUtc, decimal Amount)>> chartEntries =
        new Dictionary<string, IReadOnlyList<(DateTime, decimal)>>();
    private DateTime chartFrom;
    private DateTime chartTo;
    [ObservableProperty] private DateTime? fromDate;
    [ObservableProperty] private DateTime? toDate;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private decimal expenseTotal;
    [ObservableProperty] private decimal supplierCreditAvailable;
    [ObservableProperty] private bool hasChartData;
    [ObservableProperty] private OverviewLineChartData lineChartData = new([], []);

    public OverviewViewModel(Func<string, Task> navigateAsync)
        : this(navigateAsync, () => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public OverviewViewModel(Func<string, Task> navigateAsync, Func<HisabProDbContext> createDatabase)
    {
        this.navigateAsync = navigateAsync;
        this.createDatabase = createDatabase;
        ChartMetrics =
        [
            new("Sales", "#3478B8", true, UpdateChart),
            new("Purchases", "#E45E70", true, UpdateChart),
            new("Expenses", "#D7AD32", true, UpdateChart),
            new("Customer receipts", "#0F8A7D", false, UpdateChart)
        ];
    }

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
    public ObservableCollection<OverviewChartMetricOption> ChartMetrics { get; }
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
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            await using var database = createDatabase();
            var settings = await database.BusinessConfigurations
                .AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == 1);
            BusinessName = !string.IsNullOrWhiteSpace(settings?.TradeName)
                ? settings.TradeName
                : !string.IsNullOrWhiteSpace(settings?.BusinessName)
                    ? settings.BusinessName
                    : "Your business";

            var today = DateTime.Today;
            var startMonth = settings?.FinancialYearStartMonth is >= 1 and <= 12
                ? settings.FinancialYearStartMonth : 4;
            var localStart = today.Month >= startMonth
                ? new DateTime(today.Year, startMonth, 1)
                : new DateTime(today.Year - 1, startMonth, 1);
            if (resetDateRange || (!dateRangeInitialized && FromDate is null && ToDate is null))
            {
                FromDate = localStart;
                ToDate = localStart.AddYears(1).AddDays(-1);
            }
            dateRangeInitialized = true;
            resetDateRange = false;
            if (FromDate is null || ToDate is null)
            {
                ErrorMessage = "Choose both From and To dates, then select Apply dates.";
                return;
            }
            var from = FromDate.Value.Date;
            var to = ToDate.Value.Date;
            if (from > to)
            {
                ErrorMessage = "From date must be on or before To date.";
                return;
            }
            if (to == DateTime.MaxValue.Date)
            {
                ErrorMessage = "Choose a To date earlier than 31 Dec 9999.";
                return;
            }
            var startUtc = DateTime.SpecifyKind(from, DateTimeKind.Local).ToUniversalTime();
            var endUtc = DateTime.SpecifyKind(to.AddDays(1), DateTimeKind.Local).ToUniversalTime();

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
                    invoice.Id,
                    invoice.PurchasedAtUtc,
                    invoice.PurchaseNumber,
                    invoice.SupplierName,
                    invoice.GrandTotal,
                    invoice.AmountPaid
                })
                .ToListAsync();

            var allPurchases = await database.PurchaseInvoices.AsNoTracking().ToListAsync();
            var allNotes = await database.SupplierNotes.AsNoTracking().Include(note => note.PurchaseInvoice).ToListAsync();
            var periodNotes = allNotes.Where(note => note.DocumentDateUtc >= startUtc && note.DocumentDateUtc < endUtc).ToList();
            var expenses = await database.BusinessExpenses.AsNoTracking()
                .Where(expense => !expense.IsVoided && expense.PaidAtUtc >= startUtc && expense.PaidAtUtc < endUtc).ToListAsync();
            var payments = await database.CustomerPayments.AsNoTracking()
                .Where(payment => payment.ReceivedAtUtc >= startUtc && payment.ReceivedAtUtc < endUtc).ToListAsync();
            chartFrom = from;
            chartTo = to;
            chartEntries = new Dictionary<string, IReadOnlyList<(DateTime, decimal)>>
            {
                ["Sales"] = sales.Select(invoice => (invoice.IssuedAtUtc, invoice.GrandTotal)).ToList(),
                ["Purchases"] = purchases.Select(invoice => (invoice.PurchasedAtUtc, invoice.GrandTotal))
                    .Concat(periodNotes.Select(note => (note.DocumentDateUtc, note.PayableChange))).ToList(),
                ["Expenses"] = expenses.Select(expense => (expense.PaidAtUtc, expense.Amount)).ToList(),
                ["Customer receipts"] = payments.Select(payment => (payment.ReceivedAtUtc, payment.AmountReceived)).ToList()
            };
            UpdateChart();
            var supplierBalances = SupplierBalances.Calculate(allPurchases, allNotes);
            var changesByInvoice = allNotes.GroupBy(note => note.PurchaseInvoiceId)
                .ToDictionary(group => group.Key, group => group.Sum(note => note.PayableChange));
            SupplierCreditAvailable = supplierBalances.Sum(balance => Math.Max(0, -balance.Balance));
            ExpenseTotal = expenses.Sum(expense => expense.Amount);
            SalesTotal = sales.Sum(invoice => invoice.GrandTotal);
            Receivables = sales.Sum(invoice => Math.Max(0, invoice.GrandTotal - invoice.AmountPaid));
            PurchaseTotal = purchases.Sum(invoice => invoice.GrandTotal) + periodNotes.Sum(note => note.PayableChange);
            Payables = supplierBalances.Sum(balance => Math.Max(0, balance.Balance));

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
                    invoice.GrandTotal - invoice.AmountPaid + changesByInvoice.GetValueOrDefault(invoice.Id))))
                .Concat(periodNotes.Select(note => new OverviewActivityRow(note.DocumentDateUtc, note.KindLabel,
                    note.NoteNumber, note.PurchaseInvoice!.SupplierName, note.TotalAmount, note.PayableChange)))
                .Concat(expenses.Select(expense => new OverviewActivityRow(expense.PaidAtUtc, "Expense",
                    expense.ExpenseNumber, expense.Payee, expense.Amount, 0)))
                .Concat(payments.Select(payment => new OverviewActivityRow(payment.ReceivedAtUtc, "Customer payment",
                    payment.PaymentNumber, payment.CustomerName, payment.AmountReceived, 0)))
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
            var prefix = from == localStart && to == localStart.AddYears(1).AddDays(-1)
                ? "Financial year" : "Selected period";
            PeriodLabel = $"{prefix} · {from:dd MMM yyyy} – {to:dd MMM yyyy}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load the business overview from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load the business overview: {exception.Message}";
        }
        finally { IsBusy = false; }
    }

    private void UpdateChart()
    {
        var dayCount = Math.Max(1, (chartTo - chartFrom).Days + 1);
        var bucketDays = dayCount <= 45 ? 1 : dayCount <= 120 ? 7 : 0;
        var useYears = dayCount > 730;
        var buckets = new List<(DateTime Start, DateTime End, string Label)>();
        if (bucketDays > 0)
        {
            for (var start = chartFrom; start <= chartTo; start = start.AddDays(bucketDays))
                buckets.Add((start, start.AddDays(bucketDays), start.ToString("dd MMM")));
        }
        else if (useYears)
        {
            for (var start = new DateTime(chartFrom.Year, 1, 1); start <= chartTo; start = start.AddYears(1))
                buckets.Add((start, start.AddYears(1), start.ToString("yyyy")));
        }
        else
        {
            for (var start = new DateTime(chartFrom.Year, chartFrom.Month, 1); start <= chartTo; start = start.AddMonths(1))
                buckets.Add((start, start.AddMonths(1), start.ToString("MMM yy")));
        }

        var series = ChartMetrics.Where(metric => metric.IsSelected)
            .Select(metric =>
            {
                var entries = chartEntries.GetValueOrDefault(metric.Name) ?? [];
                var values = buckets.Select(bucket => entries.Where(entry =>
                {
                    var localDate = entry.DateUtc.ToLocalTime().Date;
                    return localDate >= chartFrom && localDate < bucket.End && localDate <= chartTo;
                }).Sum(entry => entry.Amount)).ToList();
                return new OverviewLineSeries(metric.Name, metric.ColorHex, values);
            }).ToList();

        LineChartData = new OverviewLineChartData(buckets.Select(bucket => bucket.Label).ToList(), series);
        HasChartData = series.Any(line => line.Values.Any(value => value != 0));
    }

    [RelayCommand]
    private async Task ApplyDateRangeAsync() => await LoadAsync();

    [RelayCommand]
    private async Task ThisFinancialYearAsync()
    {
        if (IsBusy) return;
        resetDateRange = true;
        await LoadAsync();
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
    private async Task ManagePartiesAsync() => await navigateAsync("Suppliers");

    [RelayCommand]
    private async Task OpenReportsAsync() => await navigateAsync("Accounts & reports");

    [RelayCommand]
    private async Task OpenExpensesAsync() => await navigateAsync("Expenses");
}
