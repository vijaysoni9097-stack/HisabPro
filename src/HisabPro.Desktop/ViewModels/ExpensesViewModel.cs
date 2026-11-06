using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Accounting;
using HisabPro.Infrastructure.Accounting;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record ExpenseRow(BusinessExpense Expense)
{
    public int Id => Expense.Id;
    public string Number => Expense.ExpenseNumber;
    public string Payee => Expense.Payee;
    public string Category => Expense.Category;
    public string Description => Expense.Description;
    public decimal Amount => Expense.Amount;
    public string DateLabel => Expense.PaidAtUtc.ToLocalTime().ToString("dd MMM yyyy");
    public string PaymentLabel => $"{Expense.PaymentMode} · {Expense.PaymentReference ?? "No reference"}";
    public string StateLabel => Expense.IsVoided ? $"Voided · {Expense.VoidReason}" : "Recorded";
    public bool CanVoid => !Expense.IsVoided;
}

public partial class ExpensesViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private readonly ExpensesService service;
    private List<BusinessExpense> expenses = [];
    private Guid operationId = Guid.NewGuid();
    public ExpensesViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public ExpensesViewModel(Func<HisabProDbContext> createDatabase, Func<bool>? canWrite = null)
    {
        this.createDatabase = createDatabase;
        service = new ExpensesService(createDatabase, canWrite);
    }

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string category = ExpenseCategories.All[0];
    [ObservableProperty] private string payee = string.Empty;
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private decimal amount;
    [ObservableProperty] private DateTime? expenseDate = DateTime.Today;
    [ObservableProperty] private string paymentMode = ExpenseCategories.PaymentModes[0];
    [ObservableProperty] private string paymentReference = string.Empty;
    [ObservableProperty] private ExpenseRow? selectedExpense;
    [ObservableProperty] private string voidReason = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string selectedPeriod = "This month";
    [ObservableProperty] private string selectedStatus = "Recorded";
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private decimal monthTotal;
    [ObservableProperty] private decimal freightTotal;
    [ObservableProperty] private decimal salariesTotal;

    public ObservableCollection<string> Categories { get; } = new(ExpenseCategories.All);
    public ObservableCollection<string> PaymentModes { get; } = new(ExpenseCategories.PaymentModes);
    public ObservableCollection<string> Periods { get; } = ["This month", "All time"];
    public ObservableCollection<string> Statuses { get; } = ["Recorded", "Voided", "All entries"];
    public ObservableCollection<ExpenseRow> ExpenseRows { get; } = [];
    public bool HasError => ErrorMessage.Length > 0;
    public bool HasStatus => StatusMessage.Length > 0;
    public bool HasNoExpenses => ExpenseRows.Count == 0;
    public bool HasSelectedExpense => SelectedExpense is not null;
    public bool CanVoidSelectedExpense => SelectedExpense?.CanVoid == true;
    public decimal VisibleTotal => ExpenseRows.Where(row => row.CanVoid).Sum(row => row.Amount);
    public string ListSummary => $"{ExpenseRows.Count} entries · {VisibleTotal:N2} recorded";

    partial void OnSelectedExpenseChanged(ExpenseRow? value)
    {
        VoidReason = string.Empty;
        OnPropertyChanged(nameof(HasSelectedExpense));
        OnPropertyChanged(nameof(CanVoidSelectedExpense));
    }
    partial void OnSearchTextChanged(string value) => ApplyFilters();
    partial void OnSelectedPeriodChanged(string value) => ApplyFilters();
    partial void OnSelectedStatusChanged(string value) => ApplyFilters();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true; ErrorMessage = string.Empty;
        try { await LoadDataAsync(); }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        { ErrorMessage = $"Could not load expenses: {exception.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task LoadDataAsync()
    {
        await using var database = createDatabase();
        expenses = await database.BusinessExpenses.AsNoTracking()
            .OrderByDescending(expense => expense.PaidAtUtc).ThenByDescending(expense => expense.Id).ToListAsync();
        var month = expenses.Where(expense => !expense.IsVoided && IsThisMonth(expense.PaidAtUtc)).ToList();
        MonthTotal = month.Sum(expense => expense.Amount);
        FreightTotal = month.Where(expense => expense.Category == "Freight / transport").Sum(expense => expense.Amount);
        SalariesTotal = month.Where(expense => expense.Category == "Employee salaries").Sum(expense => expense.Amount);
        ApplyFilters();
    }

    private static bool IsThisMonth(DateTime date)
    {
        var local = date.ToLocalTime();
        return local.Year == DateTime.Today.Year && local.Month == DateTime.Today.Month;
    }

    private void ApplyFilters()
    {
        var selectedId = SelectedExpense?.Id;
        var search = SearchText.Trim();
        ExpenseRows.Clear();
        foreach (var expense in expenses.Where(expense =>
                     (SelectedPeriod != "This month" || IsThisMonth(expense.PaidAtUtc)) &&
                     (SelectedStatus == "All entries" || expense.IsVoided == (SelectedStatus == "Voided")) &&
                     (search.Length == 0 || $"{expense.ExpenseNumber} {expense.Payee} {expense.Category} {expense.Description} {expense.PaymentReference}"
                         .Contains(search, StringComparison.OrdinalIgnoreCase))))
            ExpenseRows.Add(new(expense));
        SelectedExpense = ExpenseRows.FirstOrDefault(row => row.Id == selectedId);
        OnPropertyChanged(nameof(HasNoExpenses));
        OnPropertyChanged(nameof(VisibleTotal));
        OnPropertyChanged(nameof(ListSummary));
    }

    [RelayCommand] private async Task RefreshAsync() => await LoadAsync();
    [RelayCommand]
    private async Task SaveExpenseAsync()
    {
        if (IsBusy) return;
        ErrorMessage = StatusMessage = string.Empty;
        if (ExpenseDate is null) { ErrorMessage = "Choose a payment date."; return; }
        IsBusy = true;
        try
        {
            var expense = await service.RecordAsync(new(operationId,
                DateTime.SpecifyKind(ExpenseDate.Value.Date, DateTimeKind.Local).ToUniversalTime(),
                Category, Payee, Description, Amount, PaymentMode, PaymentReference));
            operationId = Guid.NewGuid();
            Payee = Description = PaymentReference = string.Empty; Amount = 0;
            SelectedPeriod = "All time"; SelectedStatus = "Recorded"; SearchText = string.Empty;
            await LoadDataAsync();
            SelectedExpense = ExpenseRows.FirstOrDefault(row => row.Id == expense.Id);
            StatusMessage = $"{expense.ExpenseNumber} recorded as {expense.Category}.";
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or DbUpdateException)
        { ErrorMessage = $"Could not record expense: {exception.GetBaseException().Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task VoidExpenseAsync()
    {
        if (IsBusy || SelectedExpense is null) return;
        ErrorMessage = StatusMessage = string.Empty; IsBusy = true;
        try
        {
            await service.VoidAsync(SelectedExpense.Id, VoidReason);
            await LoadDataAsync();
            StatusMessage = "Expense voided. Its audit record is retained and it is excluded from expense totals.";
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or DbUpdateException)
        { ErrorMessage = $"Could not void expense: {exception.GetBaseException().Message}"; }
        finally { IsBusy = false; }
    }
}
