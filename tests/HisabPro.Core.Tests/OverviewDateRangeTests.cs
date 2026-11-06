using HisabPro.Core.Accounting;
using HisabPro.Core.Business;
using HisabPro.Core.Purchasing;
using HisabPro.Core.Sales;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class OverviewDateRangeTests
{
    [Fact]
    public async Task DefaultsToConfiguredFinancialYearAndCanResetAfterCustomSelection()
    {
        using var fixture = new OverviewFixture(startMonth: 7);
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        var today = DateTime.Today;
        var start = new DateTime(today.Month >= 7 ? today.Year : today.Year - 1, 7, 1);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(start, vm.FromDate);
        Assert.Equal(start.AddYears(1).AddDays(-1), vm.ToDate);
        Assert.StartsWith("Financial year", vm.PeriodLabel);
        vm.FromDate = today.AddDays(-3);
        vm.ToDate = today;
        await vm.ApplyDateRangeCommand.ExecuteAsync(null);
        Assert.StartsWith("Selected period", vm.PeriodLabel);
        await vm.ThisFinancialYearCommand.ExecuteAsync(null);
        Assert.Equal(start, vm.FromDate);
        Assert.Equal(start.AddYears(1).AddDays(-1), vm.ToDate);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task FiltersWholeLocalDaysAndIncludesSupplierNotesAndNonVoidedExpenses()
    {
        using var fixture = new OverviewFixture();
        var day = new DateTime(2026, 5, 12);
        var startUtc = LocalUtc(day);
        var endUtc = LocalUtc(day.AddDays(1));
        using (var database = fixture.CreateDatabase())
        {
            database.SalesInvoices.AddRange(
                Sale("BEFORE", startUtc.AddTicks(-1), 1000),
                Sale("FIRST", startUtc, 100, 25),
                Sale("LAST", endUtc.AddTicks(-1), 200, 100),
                Sale("AFTER", endUtc, 2000));
            var oldPurchase = Purchase("OLD", startUtc.AddDays(-10), 1000, 200);
            database.PurchaseInvoices.AddRange(oldPurchase,
                Purchase("FIRST", startUtc, 300, 100),
                Purchase("LAST", endUtc.AddTicks(-1), 400, 400),
                Purchase("AFTER", endUtc, 2000, 2000));
            database.SupplierNotes.AddRange(
                new SupplierNote { OperationId = Guid.NewGuid(), NoteNumber = "IN", Kind = SupplierNoteKind.SupplierCredit,
                    PurchaseInvoice = oldPurchase, DocumentDateUtc = startUtc.AddHours(3), Reason = "Adjustment", TotalAmount = 50 },
                new SupplierNote { OperationId = Guid.NewGuid(), NoteNumber = "OUT", Kind = SupplierNoteKind.SupplierDebit,
                    PurchaseInvoice = oldPurchase, DocumentDateUtc = endUtc, Reason = "Adjustment", TotalAmount = 20 });
            database.BusinessExpenses.AddRange(
                Expense("BEFORE", startUtc.AddTicks(-1), 1000),
                Expense("FIRST", startUtc, 10),
                Expense("LAST", endUtc.AddTicks(-1), 20),
                Expense("AFTER", endUtc, 2000),
                Expense("VOID", startUtc.AddHours(5), 3000, isVoided: true));
            await database.SaveChangesAsync();
        }
        var vm = fixture.ViewModel;
        vm.FromDate = vm.ToDate = day;
        await vm.ApplyDateRangeCommand.ExecuteAsync(null);
        Assert.False(vm.HasError, vm.ErrorMessage);
        Assert.Equal(300, vm.SalesTotal);
        Assert.Equal(175, vm.Receivables);
        Assert.Equal(650, vm.PurchaseTotal);
        Assert.Equal(30, vm.ExpenseTotal);
        Assert.Equal(970, vm.Payables); // Current supplier balances include purchases and notes outside the range.
        Assert.Equal(7, vm.RecentActivity.Count);
        Assert.All(vm.RecentActivity, row => Assert.True(row.OccurredAtUtc >= startUtc && row.OccurredAtUtc < endUtc));
        Assert.Contains(vm.RecentActivity, row => row.Reference == "IN" && row.DocumentType == "Supplier credit note");
        Assert.DoesNotContain(vm.RecentActivity, row => row.Reference == "VOID");
        Assert.Contains("12 May 2026 – 12 May 2026", vm.PeriodLabel);
    }

    [Fact]
    public async Task RefreshAndNavigationReloadKeepTheSelectedRangeAndFetchNewRecords()
    {
        using var fixture = new OverviewFixture();
        var vm = fixture.ViewModel;
        await vm.LoadAsync();
        vm.FromDate = new DateTime(2025, 1, 1);
        vm.ToDate = new DateTime(2025, 1, 31);
        await vm.ApplyDateRangeCommand.ExecuteAsync(null);
        Assert.Equal(0, vm.SalesTotal);
        using (var database = fixture.CreateDatabase())
        {
            database.SalesInvoices.Add(Sale("JAN", LocalUtc(new DateTime(2025, 1, 31, 23, 59, 59)), 50));
            await database.SaveChangesAsync();
        }
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(50, vm.SalesTotal);
        await vm.LoadAsync();
        Assert.Equal(new DateTime(2025, 1, 1), vm.FromDate);
        Assert.Equal(new DateTime(2025, 1, 31), vm.ToDate);
        Assert.Equal(50, vm.SalesTotal);
        vm.FromDate = vm.ToDate = new DateTime(2025, 2, 1);
        await vm.ApplyDateRangeCommand.ExecuteAsync(null);
        Assert.Equal(0, vm.SalesTotal);
        Assert.Equal(0, vm.Receivables);
        Assert.Empty(vm.RecentActivity);
        Assert.False(vm.HasRecentActivity);
    }

    [Theory]
    [InlineData("reversed")]
    [InlineData("missingFrom")]
    [InlineData("missingTo")]
    [InlineData("overflow")]
    public async Task InvalidRangeShowsErrorAndKeepsLastAppliedResults(string invalid)
    {
        using var fixture = new OverviewFixture();
        var vm = fixture.ViewModel;
        using (var database = fixture.CreateDatabase())
        {
            database.SalesInvoices.Add(Sale("TODAY", DateTime.UtcNow, 75));
            await database.SaveChangesAsync();
        }
        await vm.LoadAsync();
        Assert.Equal(75, vm.SalesTotal);
        var period = vm.PeriodLabel;
        if (invalid == "reversed") { vm.FromDate = DateTime.Today; vm.ToDate = DateTime.Today.AddDays(-1); }
        else if (invalid == "missingFrom") vm.FromDate = null;
        else if (invalid == "missingTo") vm.ToDate = null;
        else vm.ToDate = DateTime.MaxValue;
        await vm.ApplyDateRangeCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.False(vm.IsBusy);
        Assert.Equal(75, vm.SalesTotal);
        Assert.Equal(period, vm.PeriodLabel);
    }

    private static DateTime LocalUtc(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Local).ToUniversalTime();
    private static SalesInvoice Sale(string number, DateTime utc, decimal total, decimal paid = 0) => new()
    {
        InvoiceNumber = number, IssuedAtUtc = utc, CustomerName = "Customer", SellerStateCode = "27",
        PlaceOfSupplyStateCode = "27", GrandTotal = total, AmountPaid = paid, PaymentMode = "Cash"
    };
    private static PurchaseInvoice Purchase(string number, DateTime utc, decimal total, decimal paid) => new()
    {
        PurchaseNumber = number, PurchasedAtUtc = utc, SupplierName = "Supplier", SellerStateCode = "27",
        SupplierStateCode = "27", GrandTotal = total, AmountPaid = paid, PaymentMode = "Cash"
    };
    private static BusinessExpense Expense(string number, DateTime utc, decimal amount, bool isVoided = false) => new()
    {
        OperationId = Guid.NewGuid(), ExpenseNumber = number, PaidAtUtc = utc, Amount = amount, IsVoided = isVoided,
        Category = "Other", Payee = "Payee", Description = "Expense", PaymentMode = "Cash"
    };

    private sealed class OverviewFixture : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
        private readonly DbContextOptions<HisabProDbContext> options;
        public OverviewViewModel ViewModel { get; }
        public OverviewFixture(int startMonth = 4)
        {
            connection.Open();
            options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(connection).Options;
            using var database = CreateDatabase();
            database.Database.Migrate();
            database.BusinessConfigurations.Add(new BusinessConfiguration { Id = 1, BusinessName = "Sample business", FinancialYearStartMonth = startMonth });
            database.SaveChanges();
            ViewModel = new OverviewViewModel(_ => Task.CompletedTask, CreateDatabase);
        }
        public HisabProDbContext CreateDatabase() => new(options);
        public void Dispose() => connection.Dispose();
    }
}
