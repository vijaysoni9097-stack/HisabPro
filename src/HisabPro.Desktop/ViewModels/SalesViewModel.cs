using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Inventory;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Messaging;
using HisabPro.Infrastructure.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record ProductOption(
    int Id,
    string Name,
    string Sku,
    string UnitCode,
    string? HsnSac,
    decimal SellingPrice,
    decimal GstRatePercent)
{
    public string DisplayName => $"{Name} · {Sku}";
}

public sealed record SalesCustomerOption(
    int Id,
    string Name,
    string? Gstin,
    string? StateCode,
    string? PhoneNumber,
    bool HasWhatsAppConsent,
    decimal OutstandingDue = 0,
    decimal AvailableAdvance = 0)
{
    public string DisplayName => Gstin is null ? Name : $"{Name} · {Gstin}";
}

public sealed record RecentInvoiceRow(
    string InvoiceNumber,
    DateTime IssuedAtUtc,
    string CustomerName,
    decimal GrandTotal,
    decimal AmountPaid,
    DateTime? SettledAtUtc = null,
    string? PhoneNumber = null)
{
    public System.Windows.Input.ICommand OpenCommand { get; init; } = null!;
    public decimal AdvanceRemaining { get; init; }
    public decimal CreditBalance => -AdvanceRemaining;
    public bool HasCreditBalance => AdvanceRemaining > 0;
    public decimal BalanceDue => Math.Max(0, GrandTotal - AmountPaid);
    public string PaymentStatus => BalanceDue == 0 ? "Paid" : AmountPaid > 0 ? "Partially paid" : "Unpaid";
    public string DateLabel => IssuedAtUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm");
    public string ClearedLabel => SettledAtUtc is DateTime date ? $"Cleared {date.ToLocalTime():dd MMM yyyy HH:mm}" : "Balance outstanding";
    public string PaymentDateSummary => SettledAtUtc is DateTime date ? $"Paid on {date.ToLocalTime():dd MMM yyyy HH:mm}" : BalanceDue > 0 ? "Payment pending" : "Payment date not recorded";
}

public sealed record RecentCreditNoteRow(
    int Id,
    string InvoiceNumber,
    DateTime CreatedAtUtc,
    string CustomerName,
    decimal AmountDue,
    string NotificationStatus,
    string? LastNotificationError,
    bool CanRetryNotification,
    System.Windows.Input.ICommand RetryCommand,
    decimal OriginalAmountDue = 0,
    DateTime? SettledAtUtc = null,
    string? PhoneNumber = null)
{
    public System.Windows.Input.ICommand OpenInvoiceCommand { get; init; } = null!;
    public string PaymentStatus => AmountDue == 0 ? "Cleared" : AmountDue < OriginalAmountDue ? "Partially cleared" : "Unpaid";
    public string ClearedLabel => SettledAtUtc is DateTime date ? $"Cleared {date.ToLocalTime():dd MMM yyyy HH:mm}" : "Balance outstanding";
    public bool HasNotificationError => !string.IsNullOrEmpty(LastNotificationError);
}

public sealed record CustomerPaymentHistoryRow(string PaymentNumber, DateTime ReceivedAtUtc, string CustomerName,
    string PhoneNumber, string PaymentMode, decimal AmountReceived, decimal AdvanceUsed, decimal AdvanceAdded,
    decimal AdvanceRemaining, decimal ChangeGiven, string AllocationDetails)
{
    public decimal CreditDeduction => -AdvanceUsed;
    public decimal CreditAddedBalance => -AdvanceAdded;
    public decimal CreditRemainingBalance => -AdvanceRemaining;
    public bool HasNewPayment => AmountReceived > 0;
    public bool HasCreditUsed => AdvanceUsed > 0;
    public bool HasCreditAdded => AdvanceAdded > 0;
    public bool HasCreditLeft => AdvanceRemaining > 0;
    public bool HasChange => ChangeGiven > 0;
    public string DateLabel => ReceivedAtUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm");
}

public partial class SalesLineViewModel : ObservableObject
{
    private readonly Action<SalesLineViewModel> onChanged;
    public IReadOnlyList<decimal> GstRateOptions => GstRateChoices.All;

    public SalesLineViewModel(Action<SalesLineViewModel> onChanged) => this.onChanged = onChanged;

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
    private bool isGstEnabled = true;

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

    partial void OnProductIdChanged(int? value) => onChanged(this);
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

    public static SalesLineViewModel FromProduct(ProductOption product, Action<SalesLineViewModel> onChanged)
    {
        return new SalesLineViewModel(onChanged)
        {
            ProductId = product.Id,
            ItemName = product.Name,
            UnitCode = product.UnitCode,
            HsnSac = product.HsnSac,
            UnitPrice = product.SellingPrice,
            GstRatePercent = product.GstRatePercent
        };
    }
}

public partial class SalesViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private readonly Func<bool> canWrite;
    private readonly Func<int, Task> notifyCredit;
    private readonly Func<WhatsAppCreditMessage, Task<WhatsAppSendResult>> sendWhatsAppMessage;
    private readonly Func<WhatsAppInvoice, Task<WhatsAppSendResult>> sendWhatsAppInvoice;
    private bool updatingCustomer;
    private bool updatingPlace;
    private bool placeFollowsSeller = true;
    private bool consentEdited;
    private string lookupPhone = string.Empty;
    private Guid invoicePaymentOperationId = Guid.NewGuid();
    private Guid accountPaymentOperationId = Guid.NewGuid();
    private List<RecentInvoiceRow> invoiceHistory = [];
    private List<RecentCreditNoteRow> creditHistory = [];
    private List<CustomerPaymentHistoryRow> paymentHistory = [];
    [ObservableProperty] private bool includePreviousDues = true;
    [ObservableProperty] private bool useCustomerCredit = true;
    [ObservableProperty] private bool keepExtraAsCredit;
    [ObservableProperty] private decimal accountAmountReceived;
    [ObservableProperty] private string accountPaymentMode = "Cash";
    [ObservableProperty] private string historySearchText = string.Empty;
    public ObservableCollection<string> AccountPaymentModes { get; } = new(["Cash", "UPI", "Card", "Bank transfer"]);
    public ObservableCollection<CustomerPaymentHistoryRow> CustomerPaymentHistory { get; } = [];
    public bool HasSelectedCustomer => SelectedCustomer is not null;
    public decimal PreviousDues => SelectedCustomer?.OutstandingDue ?? 0;
    public decimal AvailableCustomerCredit => SelectedCustomer?.AvailableAdvance ?? 0;
    public bool HasPreviousDues => PreviousDues > 0;
    public bool HasCustomerCredit => AvailableCustomerCredit > 0;
    public decimal TotalBeforeCredit => GrandTotal + (IncludePreviousDues ? PreviousDues : 0);
    public decimal CustomerCreditApplied => UseCustomerCredit ? Math.Min(AvailableCustomerCredit, TotalBeforeCredit) : 0;
    public decimal CustomerCreditDeduction => -CustomerCreditApplied;
    public decimal AvailableCustomerCreditBalance => -AvailableCustomerCredit;
    public decimal TotalToCollect => Math.Max(0, TotalBeforeCredit - CustomerCreditApplied);
    public decimal AdvanceAdded => KeepExtraAsCredit ? Math.Max(0, AmountPaid - TotalToCollect) : 0;
    public decimal CreditAfterPayment => AvailableCustomerCredit - CustomerCreditApplied + AdvanceAdded;
    public decimal CreditBalanceAfterPayment => -CreditAfterPayment;
    public bool HasAdvanceAfterPayment => CreditAfterPayment > 0;
    public bool HasCustomerCreditApplied => CustomerCreditApplied > 0;
    partial void OnIncludePreviousDuesChanged(bool value) => NotifyCustomerAccount();
    partial void OnUseCustomerCreditChanged(bool value) => NotifyCustomerAccount();
    partial void OnKeepExtraAsCreditChanged(bool value) { ErrorMessage = string.Empty; NotifyCustomerAccount(); }
    partial void OnHistorySearchTextChanged(string value) => FilterHistory();
    private void NotifyCustomerAccount()
    {
        foreach (var property in new[] { nameof(HasSelectedCustomer), nameof(PreviousDues), nameof(AvailableCustomerCredit),
            nameof(HasPreviousDues), nameof(HasCustomerCredit), nameof(TotalBeforeCredit), nameof(CustomerCreditApplied),
            nameof(CustomerCreditDeduction), nameof(AvailableCustomerCreditBalance),
            nameof(TotalToCollect), nameof(HasCustomerCreditApplied) }) OnPropertyChanged(property);
        NotifyPaymentAmounts();
    }
    private void FilterHistory()
    {
        var search = HistorySearchText.Trim();
        bool Matches(params string?[] values) => search.Length == 0 || values.Any(value => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)
            || (CustomerPhone.TryNormalize(search, out var phone) && values.Any(value => CustomerPhone.TryNormalize(value, out var stored) && stored == phone));
        RecentInvoices.Clear();
        foreach (var row in invoiceHistory.Where(row => Matches(row.InvoiceNumber, row.CustomerName, row.PhoneNumber))) RecentInvoices.Add(row);
        RecentCreditNotes.Clear();
        foreach (var row in creditHistory.Where(row => Matches(row.InvoiceNumber, row.CustomerName, row.PhoneNumber))) RecentCreditNotes.Add(row);
        CustomerPaymentHistory.Clear();
        foreach (var row in paymentHistory.Where(row => Matches(row.PaymentNumber, row.CustomerName, row.PhoneNumber, row.AllocationDetails))) CustomerPaymentHistory.Add(row);
        OnPropertyChanged(nameof(HasVisibleInvoices));
        OnPropertyChanged(nameof(EmptyHistoryMessage));
    }
    [RelayCommand] private void ShowCustomerHistory()
    {
        HistorySearchText = SelectedCustomer?.PhoneNumber ?? CustomerPhoneNumber;
        IsInvoiceHistory = true;
    }
    private CustomerPaymentRequest PaymentRequest(Guid operationId, decimal amount, string mode, bool includePrevious, bool useAdvance, bool keepExtra)
        => new(operationId, amount, mode, includePrevious, useAdvance, keepExtra, PreviousDues, AvailableCustomerCredit);

    [RelayCommand]
    private async Task RecordCustomerPaymentAsync()
    {
        if (IsBusy) return;
        ErrorMessage = StatusMessage = string.Empty;
        LastSavedInvoiceId = null;
        if (!canWrite()) { ErrorMessage = LicenseRuntime.ReadOnlyMessage; return; }
        if (SelectedCustomer is null) { ErrorMessage = "Enter a registered customer's phone number first."; return; }
        IsBusy = true;
        var committed = false;
        try
        {
            await using var database = createDatabase();
            await using var transaction = await database.Database.BeginTransactionAsync();
            var customer = await database.Customers.SingleAsync(item => item.Id == SelectedCustomer.Id);
            if (!CustomerPhone.TryNormalize(customer.PhoneNumber, out var phone) ||
                !CustomerPhone.TryNormalize(CustomerPhoneNumber, out var enteredPhone) || phone != enteredPhone)
                throw new InvalidOperationException("The customer's phone changed. Select Check number before recording payment.");
            var result = await CustomerAccountsService.PostAsync(database, customer, null,
                PaymentRequest(accountPaymentOperationId, AccountAmountReceived, AccountPaymentMode, true, UseCustomerCredit, true), DateTime.UtcNow);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            committed = true;
            accountPaymentOperationId = Guid.NewGuid();
            AccountAmountReceived = 0;
            await LoadDataAsync();
            StatusMessage = $"Payment {result.Payment!.PaymentNumber} saved. Still to pay: {MoneyText.Format(PreviousDues)}. Customer credit left: {MoneyText.Format(-AvailableCustomerCredit)}.";
            await NotifyPaymentAsync(result.Payment.Id);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or DbUpdateException)
        { ErrorMessage = committed ? $"Payment was saved, but refresh failed: {exception.GetBaseException().Message}" : $"Could not record payment: {exception.GetBaseException().Message}"; }
        finally { IsBusy = false; }
    }

    public SalesViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public SalesViewModel(Func<HisabProDbContext> createDatabase, Func<bool>? canWrite = null,
        Func<int, Task>? notifyCredit = null,
        Func<WhatsAppCreditMessage, Task<WhatsAppSendResult>>? sendWhatsAppMessage = null,
        Func<WhatsAppInvoice, Task<WhatsAppSendResult>>? sendWhatsAppInvoice = null)
    {
        this.createDatabase = createDatabase;
        this.canWrite = canWrite ?? (() => LicenseRuntime.CanWrite);
        this.notifyCredit = notifyCredit ?? SendCreditNotificationAsync;
        this.sendWhatsAppMessage = sendWhatsAppMessage ?? SendWhatsAppMessageAsync;
        this.sendWhatsAppInvoice = sendWhatsAppInvoice ?? SendWhatsAppInvoiceAsync;
    }
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string customerPhoneNumber = string.Empty;
    [ObservableProperty] private bool customerWhatsAppConsent;
    [ObservableProperty] private string customerLookupMessage = "Enter a phone to find or save a customer. Leave it blank for a walk-in sale.";
    public ObservableCollection<SalesCustomerOption> MatchingCustomers { get; } = [];
    public ObservableCollection<SalesCustomerOption> CustomerSuggestions { get; } = [];
    public bool HasMultipleCustomerMatches => MatchingCustomers.Count > 1;
    public bool HasCustomerSuggestions => CustomerSuggestions.Count > 0;
    public bool HasCustomerPhone => !string.IsNullOrWhiteSpace(CustomerPhoneNumber);
    public bool HasValidCustomerPhone => CustomerPhone.TryNormalize(CustomerPhoneNumber, out _);
    public string CustomerSaveButtonText => SelectedCustomer is null ? "Save customer" : "Update customer";

    partial void OnCustomerPhoneNumberChanged(string value)
    {
        OnPropertyChanged(nameof(HasCustomerPhone));
        OnPropertyChanged(nameof(HasValidCustomerPhone));
        OnPropertyChanged(nameof(CustomerNameWatermark));
        if (!updatingCustomer)
        {
            if (!IsBusy) StatusMessage = string.Empty;
            ApplyCustomerLookup();
        }
    }
    partial void OnCustomerWhatsAppConsentChanged(bool value)
    {
        if (!updatingCustomer) consentEdited = true;
    }

    private void SetPlaceOfSupply(string? state)
    {
        updatingPlace = true;
        placeFollowsSeller = !IsStateCode(state ?? string.Empty);
        PlaceOfSupplyStateCode = placeFollowsSeller ? SellerStateCode : state!;
        updatingPlace = false;
    }

    private void ApplyCustomerProfile(SalesCustomerOption option, bool preserveDraft)
    {
        updatingCustomer = true;
        SelectedCustomer = option;
        if (!preserveDraft)
        {
            CustomerName = option.Name;
            CustomerGstin = option.Gstin ?? string.Empty;
            CustomerWhatsAppConsent = option.HasWhatsAppConsent;
            consentEdited = false;
            SetPlaceOfSupply(option.StateCode ?? (option.Gstin?.Length == 15 ? option.Gstin[..2] : null));
        }
        updatingCustomer = false;
        CustomerLookupMessage = "Customer found. Their balance is shown below.";
        OnPropertyChanged(nameof(CustomerSaveButtonText));
        NotifyCustomerAccount();
    }

    private void ApplyCustomerLookup(bool force = false, bool preserveDraft = false)
    {
        var valid = CustomerPhone.TryNormalize(CustomerPhoneNumber, out var phone);
        if (!force && phone == lookupPhone && valid)
        {
            RefreshCustomerSuggestions();
            return;
        }
        var previous = SelectedCustomer;
        var samePhone = valid && phone == lookupPhone;
        if (!samePhone)
        {
            updatingCustomer = true;
            CustomerWhatsAppConsent = false;
            consentEdited = false;
            KeepExtraAsCredit = false;
            IncludePreviousDues = UseCustomerCredit = true;
            AccountAmountReceived = 0;
            if (previous is not null)
            {
                CustomerName = CustomerGstin = string.Empty;
                SetPlaceOfSupply(null);
            }
            SelectedCustomer = null;
            updatingCustomer = false;
        }
        lookupPhone = phone;
        var matches = valid ? Customers.Where(customer =>
            CustomerPhone.TryNormalize(customer.PhoneNumber, out var stored) && stored == phone).ToList() : [];
        updatingCustomer = true;
        MatchingCustomers.Clear();
        foreach (var match in matches) MatchingCustomers.Add(match);
        var selected = matches.Count == 1 ? matches[0] : matches.FirstOrDefault(customer => samePhone && customer.Id == previous?.Id);
        SelectedCustomer = selected;
        updatingCustomer = false;
        if (selected is not null) ApplyCustomerProfile(selected, preserveDraft && samePhone && previous?.Id == selected.Id);
        else
        {
            if (previous is not null && samePhone)
            {
                updatingCustomer = true;
                CustomerName = CustomerGstin = string.Empty;
                CustomerWhatsAppConsent = false; consentEdited = false; SetPlaceOfSupply(null);
                updatingCustomer = false;
            }
            CustomerLookupMessage = !HasCustomerPhone
                ? "Enter a phone to find a customer. Leave it blank for a fully paid walk-in sale."
                : !valid ? "Enter a complete 10-digit Indian number, or use + and the country code."
                : matches.Count > 1 ? "Several customers share this number. Choose the correct record below."
                : "New customer. Enter a name; details save automatically with the bill.";
        }
        RefreshCustomerSuggestions();
        OnPropertyChanged(nameof(HasMultipleCustomerMatches));
        OnPropertyChanged(nameof(HasCustomerSuggestions));
        OnPropertyChanged(nameof(CustomerSaveButtonText));
    }

    private void RefreshCustomerSuggestions()
    {
        if (SelectedCustomer is not null)
        {
            OnPropertyChanged(nameof(HasCustomerSuggestions));
            return;
        }

        CustomerSuggestions.Clear();
        var enteredDigits = PhoneDigits(CustomerPhoneNumber);
        if (enteredDigits.Length < 3)
        {
            OnPropertyChanged(nameof(HasCustomerSuggestions));
            return;
        }

        foreach (var customer in Customers.Where(customer => PhoneMatchesPrefix(customer.PhoneNumber, enteredDigits)).Take(8))
            CustomerSuggestions.Add(customer);
        OnPropertyChanged(nameof(HasCustomerSuggestions));
    }

    private static bool PhoneMatchesPrefix(string? customerPhone, string enteredDigits)
    {
        if (string.IsNullOrWhiteSpace(customerPhone)) return false;
        var rawDigits = PhoneDigits(customerPhone);
        var normalizedDigits = CustomerPhone.TryNormalize(customerPhone, out var normalized)
            ? normalized[1..] : rawDigits;
        var nationalDigits = normalizedDigits.StartsWith("91", StringComparison.Ordinal)
            ? normalizedDigits[2..] : normalizedDigits;
        return rawDigits.StartsWith(enteredDigits, StringComparison.Ordinal) ||
               normalizedDigits.StartsWith(enteredDigits, StringComparison.Ordinal) ||
               nationalDigits.StartsWith(enteredDigits, StringComparison.Ordinal);
    }

    private static string PhoneDigits(string? value) => value is null
        ? string.Empty : new string(value.Where(character => character is >= '0' and <= '9').ToArray());

    [RelayCommand]
    private void ClearCustomer()
    {
        updatingCustomer = true;
        SelectedCustomer = null;
        CustomerPhoneNumber = CustomerName = CustomerGstin = string.Empty;
        CustomerWhatsAppConsent = false; consentEdited = false;
        SetPlaceOfSupply(null);
        lookupPhone = string.Empty;
        IncludePreviousDues = UseCustomerCredit = true;
        KeepExtraAsCredit = false;
        AccountAmountReceived = 0;
        IsCustomerOptionsExpanded = IsAccountPaymentExpanded = false;
        IsCustomerGstExpanded = false;
        updatingCustomer = false;
        ApplyCustomerLookup(true);
    }

    private SalesCustomerEntry CustomerEntry() => new(CustomerName, CustomerPhoneNumber, ApplyGst ? CustomerGstin : null,
        SelectedCustomer?.Id, consentEdited ? CustomerWhatsAppConsent : null, UpdateGstin: ApplyGst);

    [RelayCommand]
    private async Task CheckCustomerPhoneAsync()
    {
        if (IsBusy) return;
        IsBusy = true; ErrorMessage = string.Empty;
        try { await LoadCustomersAsync(); }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        { ErrorMessage = $"Could not check the customer phone: {exception.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SaveCustomerAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;
        if (!canWrite()) { ErrorMessage = LicenseRuntime.ReadOnlyMessage; return; }
        IsBusy = true;
        try
        {
            await using var database = createDatabase();
            await using var transaction = await database.Database.BeginTransactionAsync();
            var customer = await SalesCustomerRegistry.SaveAsync(database, CustomerEntry());
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            consentEdited = false;
            await LoadCustomersAsync();
            CustomerLookupMessage = $"Customer “{customer.Name}” saved. Continue with the invoice below.";
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or DbUpdateException)
        { ErrorMessage = $"Could not save customer: {exception.GetBaseException().Message}"; }
        finally { IsBusy = false; }
    }

    private async Task LoadCustomersAsync()
    {
        await using var database = createDatabase();
        var rows = await database.Customers.AsNoTracking().OrderBy(customer => customer.Name)
            .Select(customer => new SalesCustomerOption(customer.Id, customer.Name, customer.Gstin,
                customer.StateCode, customer.PhoneNumber, customer.HasWhatsAppConsent)).ToListAsync();
        var balances = await CustomerAccountsService.LoadBalancesAsync(database);
        Customers.Clear();
        foreach (var row in rows)
        {
            balances.TryGetValue(row.Id, out var balance);
            Customers.Add(row with { OutstandingDue = balance?.Outstanding ?? 0, AvailableAdvance = balance?.Advance ?? 0 });
        }
        ApplyCustomerLookup(true, true);
    }

    [ObservableProperty] private bool isInvoiceHistory;
    public bool IsInvoiceEditor => !IsInvoiceHistory;
    partial void OnIsInvoiceHistoryChanged(bool value) => OnPropertyChanged(nameof(IsInvoiceEditor));
    [RelayCommand] private void ShowInvoiceEditor() => IsInvoiceHistory = false;
    [RelayCommand] private void ShowInvoiceHistory() => IsInvoiceHistory = true;
    private static readonly string[] PaymentModes = ["Cash", "UPI", "Card", "Bank transfer", "Credit"];

    [ObservableProperty]
    private string customerName = string.Empty;

    [ObservableProperty]
    private string customerGstin = string.Empty;

    partial void OnCustomerGstinChanged(string? oldValue, string newValue)
    {
        OnPropertyChanged(nameof(CustomerNameWatermark));
        if (updatingCustomer) return;
        var previousGstin = oldValue?.Trim() ?? string.Empty;
        var followedPreviousGstin = previousGstin.Length == 15 && PlaceOfSupplyStateCode == previousGstin[..2];
        if (!placeFollowsSeller && !followedPreviousGstin) return;
        var gstin = newValue.Trim();
        if (Regex.IsMatch(gstin, @"^\d{2}[A-Z]{5}\d{4}[A-Z][A-Z0-9]Z[A-Z0-9]$", RegexOptions.IgnoreCase))
            SetPlaceOfSupply(gstin[..2]);
        else if (string.IsNullOrWhiteSpace(newValue)) SetPlaceOfSupply(null);
    }

    [ObservableProperty]
    private string sellerStateCode = string.Empty;

    [ObservableProperty]
    private string placeOfSupplyStateCode = string.Empty;

    [ObservableProperty]
    private string invoicePrefix = "HP";

    [ObservableProperty]
    private bool pricesIncludeGst;

    [ObservableProperty]
    private bool applyGst = true;

    [ObservableProperty]
    private bool isGstDetailsExpanded;

    [ObservableProperty]
    private bool isCustomerGstExpanded;

    [ObservableProperty]
    private decimal amountPaid;

    [ObservableProperty]
    private string selectedPaymentMode = PaymentModes[0];

    [ObservableProperty]
    private ProductOption? selectedProduct;

    [ObservableProperty]
    private SalesCustomerOption? selectedCustomer;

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
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public ObservableCollection<SalesLineViewModel> Lines { get; } = [];
    public ObservableCollection<ProductOption> Products { get; } = [];
    public ObservableCollection<SalesCustomerOption> Customers { get; } = [];
    public ObservableCollection<string> AvailablePaymentModes { get; } = new(PaymentModes);
    public ObservableCollection<RecentInvoiceRow> RecentInvoices { get; } = [];
    public ObservableCollection<RecentCreditNoteRow> RecentCreditNotes { get; } = [];
    public string CurrencySymbol => "₹";
    public decimal TotalGst => CgstTotal + SgstTotal + IgstTotal;
    public decimal BalanceDue => GstCalculator.RoundCurrency(Math.Max(0, GrandTotal + PreviousDues - CustomerCreditApplied - Math.Min(AmountPaid, TotalToCollect)));
    public bool IsCashPayment => SelectedPaymentMode == "Cash";
    public decimal ChangeDue => IsCashPayment && !KeepExtraAsCredit ? GstCalculator.RoundCurrency(Math.Max(0, AmountPaid - TotalToCollect)) : 0;
    public bool HasChangeDue => ChangeDue > 0;
    public string PaymentReceivedLabel => IsCashPayment ? "Cash received" : "Payment received";
    public bool HasNoLines => Lines.Count == 0;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public bool RequiresGstStateCodes => ApplyGst && Lines.Any(line => line.GstRatePercent > 0);
    public string GstClassificationHint => !RequiresGstStateCodes
        ? "No GST is charged on this invoice. State codes can be left blank."
        : !IsStateCode(SellerStateCode) || !IsStateCode(PlaceOfSupplyStateCode)
        ? "Enter your business and place-of-supply state codes to classify GST before saving."
        : string.Equals(SellerStateCode, PlaceOfSupplyStateCode, StringComparison.Ordinal)
            ? "Intra-state supply: CGST + SGST."
            : "Inter-state supply: IGST.";

    partial void OnSellerStateCodeChanged(string value)
    {
        if (placeFollowsSeller) SetPlaceOfSupply(null);
        OnPropertyChanged(nameof(GstClassificationHint));
        Recalculate();
    }

    partial void OnPlaceOfSupplyStateCodeChanged(string value)
    {
        if (!updatingPlace) placeFollowsSeller = string.IsNullOrWhiteSpace(value);
        OnPropertyChanged(nameof(GstClassificationHint));
        Recalculate();
    }
    partial void OnPricesIncludeGstChanged(bool value) => Recalculate();
    partial void OnApplyGstChanged(bool value)
    {
        OnPropertyChanged(nameof(CustomerNameWatermark));
        ErrorMessage = string.Empty;
        if (!value) IsGstDetailsExpanded = false;
        Recalculate();
    }
    partial void OnSelectedCustomerChanged(SalesCustomerOption? value)
    {
        if (!updatingCustomer && value is not null)
        {
            updatingCustomer = true;
            if (!CustomerPhone.TryNormalize(CustomerPhoneNumber, out var current) ||
                !CustomerPhone.TryNormalize(value.PhoneNumber, out var selected) || current != selected)
                CustomerPhoneNumber = value.PhoneNumber ?? string.Empty;
            lookupPhone = CustomerPhone.TryNormalize(CustomerPhoneNumber, out var phone) ? phone : string.Empty;
            updatingCustomer = false;
            ApplyCustomerProfile(value, false);
        }
        RefreshCustomerSuggestions();
        OnPropertyChanged(nameof(CustomerSaveButtonText));
        OnPropertyChanged(nameof(HasCustomerSuggestions));
        NotifyCustomerAccount();
    }

    partial void OnAmountPaidChanged(decimal value) => NotifyPaymentAmounts();
    partial void OnSelectedPaymentModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsCashPayment));
        OnPropertyChanged(nameof(PaymentReceivedLabel));
        NotifyPaymentAmounts();
    }
    private void NotifyPaymentAmounts()
    {
        OnPropertyChanged(nameof(BalanceDue));
        OnPropertyChanged(nameof(ChangeDue));
        OnPropertyChanged(nameof(HasChangeDue));
        OnPropertyChanged(nameof(AdvanceAdded));
        OnPropertyChanged(nameof(CreditAfterPayment));
        OnPropertyChanged(nameof(CreditBalanceAfterPayment));
        OnPropertyChanged(nameof(HasAdvanceAfterPayment));
        NotifyPaymentPresentation();
    }
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true; ErrorMessage = string.Empty;
        try { await LoadDataAsync(); }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        { ErrorMessage = $"Could not load Sales & Billing: {exception.Message}"; }
        finally { IsBusy = false; }
    }

    private async Task LoadDataAsync()
    {
        await using var database = createDatabase();
        var settings = await database.BusinessConfigurations
            .AsNoTracking()
            .SingleOrDefaultAsync(configuration => configuration.Id == 1);
        if (settings is not null)
        {
            InvoicePrefix = settings.SalesInvoicePrefix;
            if (!string.IsNullOrWhiteSpace(settings.StateCode))
            {
                SellerStateCode = settings.StateCode;
            }
        }

        var products = await database.Products
            .AsNoTracking()
            .Where(product => product.IsActive)
            .OrderBy(product => product.Name)
            .Select(product => new ProductOption(
                product.Id,
                product.Name,
                product.Sku,
                product.BaseUnitCode,
                product.HsnSac,
                product.SellingPrice,
                product.GstRatePercent))
            .ToListAsync();

        Products.Clear();
        foreach (var product in products)
        {
            Products.Add(product);
        }

        await LoadCustomersAsync();

        var invoices = await database.SalesInvoices.AsNoTracking().OrderByDescending(invoice => invoice.Id).ToListAsync();
        var allocations = await database.CustomerPaymentAllocations.AsNoTracking().Include(item => item.SalesInvoice).ToListAsync();
        var payments = await database.CustomerPayments.AsNoTracking().OrderByDescending(payment => payment.Id).ToListAsync();
        var fundedAmounts = allocations.GroupBy(allocation => allocation.FundingPaymentId)
            .ToDictionary(group => group.Key, group => group.Sum(allocation => allocation.Amount));
        var creditByInvoice = payments.Where(payment => payment.SourceSalesInvoiceId.HasValue).GroupBy(payment => payment.SourceSalesInvoiceId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(payment => Math.Max(0, payment.AmountReceived - fundedAmounts.GetValueOrDefault(payment.Id))));
        var lastPayment = allocations.GroupBy(item => item.SalesInvoiceId).ToDictionary(group => group.Key, group => group.Max(item => item.AppliedAtUtc));
        invoiceHistory = invoices.OrderByDescending(invoice => lastPayment.GetValueOrDefault(invoice.Id, invoice.IssuedAtUtc))
            .Select(invoice => new RecentInvoiceRow(invoice.InvoiceNumber, invoice.IssuedAtUtc, invoice.CustomerName,
                invoice.GrandTotal, invoice.AmountPaid, invoice.SettledAtUtc, invoice.CustomerPhoneNumber)
                { OpenCommand = new AsyncRelayCommand(() => OpenInvoiceAsync(invoice.Id)), AdvanceRemaining = creditByInvoice.GetValueOrDefault(invoice.Id) }).ToList();
        var notes = await database.CustomerCreditNotes.AsNoTracking().Include(note => note.SalesInvoice).ToListAsync();
        creditHistory = notes.OrderByDescending(note => lastPayment.GetValueOrDefault(note.SalesInvoiceId, note.CreatedAtUtc))
            .Select(note => new RecentCreditNoteRow(note.Id, note.SalesInvoice!.InvoiceNumber, note.CreatedAtUtc,
                note.CustomerName, note.AmountDue, note.NotificationStatus, note.LastNotificationError,
                note.AmountDue > 0 && note.NotificationStatus != "Accepted", new AsyncRelayCommand(() => RetryCreditNotificationAsync(note.Id)),
                note.OriginalAmountDue, note.SettledAtUtc, note.PhoneNumber)
                { OpenInvoiceCommand = new AsyncRelayCommand(() => OpenInvoiceAsync(note.SalesInvoiceId)) }).ToList();
        paymentHistory = payments.Select(payment =>
        {
            var applied = allocations.Where(item => item.SettlementPaymentId == payment.Id).ToList();
            var ownApplied = applied.Where(item => item.FundingPaymentId == payment.Id).Sum(item => item.Amount);
            var advanceUsed = applied.Where(item => item.FundingPaymentId != payment.Id).Sum(item => item.Amount);
            var remaining = payment.AmountReceived - allocations.Where(item => item.FundingPaymentId == payment.Id).Sum(item => item.Amount);
            var details = string.Join("\n", applied.GroupBy(item => item.SalesInvoiceId).Select(group =>
                $"{group.First().SalesInvoice!.InvoiceNumber} · applied {CurrencySymbol}{group.Sum(item => item.Amount):N2} · {group.First().AppliedAtUtc.ToLocalTime():dd MMM yyyy HH:mm}"));
            return new CustomerPaymentHistoryRow(payment.PaymentNumber, payment.ReceivedAtUtc, payment.CustomerName,
                payment.PhoneNumber, payment.PaymentMode, payment.AmountReceived, advanceUsed,
                payment.AmountReceived - ownApplied, remaining, payment.ChangeGiven, details);
        }).ToList();
        FilterHistory();
    }

    [RelayCommand]
    private void AddManualLine()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        var line = NewLine();
        Lines.Add(line);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        line.ItemName = "New item";
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
    }

    [RelayCommand]
    private void AddSelectedProduct()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (SelectedProduct is null)
        {
            ErrorMessage = "Select a product from the catalog first.";
            return;
        }

        var line = SalesLineViewModel.FromProduct(SelectedProduct, OnLineChanged);
        Lines.Add(line);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        OnPropertyChanged(nameof(HasNoLines));
        Recalculate();
        SelectedProduct = null;
    }

    [RelayCommand]
    private void RemoveLine(SalesLineViewModel? line)
    {
        if (line is not null)
        {
            Lines.Remove(line);
            OnPropertyChanged(nameof(HasNoLines));
            Recalculate();
        }
    }

    [RelayCommand]
    private async Task SaveInvoiceAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!canWrite())
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }

        if (!ValidateInvoice(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        IsBusy = true;
        try
        {
            await using var database = createDatabase();
            await using var transaction = await database.Database.BeginTransactionAsync();
            int? creditNoteId = null;
            var invoiceCommitted = false;

            try
            {
                var stockItemIds = Lines
                    .Where(line => line.ProductId.HasValue)
                    .Select(line => line.ProductId!.Value)
                    .Distinct()
                    .ToArray();

                var stockMovements = await database.StockMovements
                    .Where(movement => stockItemIds.Contains(movement.ProductId))
                    .ToListAsync();

                foreach (var productGroup in Lines
                             .Where(line => line.ProductId.HasValue)
                             .GroupBy(line => line.ProductId!.Value))
                {
                    var productMovements = stockMovements
                        .Where(movement => movement.ProductId == productGroup.Key);
                    var available = StockBalance.Calculate(productMovements);
                    var requested = productGroup.Sum(line => line.Quantity);
                    if (requested > available)
                    {
                        var product = Products.FirstOrDefault(item => item.Id == productGroup.Key);
                        ErrorMessage = $"Not enough stock for {product?.Name ?? "the selected product"}. Available: {available}. Requested: {requested}.";
                        await transaction.RollbackAsync();
                        return;
                    }
                }

                var customer = HasCustomerPhone
                    ? await SalesCustomerRegistry.SaveAsync(database, CustomerEntry()) : null;
                var nextId = (await database.SalesInvoices
                    .Select(invoice => (int?)invoice.Id)
                    .MaxAsync() ?? 0) + 1;
                var invoiceDate = DateTime.UtcNow;
                var settings = await database.BusinessConfigurations
                    .AsNoTracking()
                    .SingleOrDefaultAsync(configuration => configuration.Id == 1);
                var invoicePrefix = settings?.SalesInvoicePrefix ?? InvoicePrefix;
                var invoice = new SalesInvoice
                {
                    InvoiceNumber = $"{invoicePrefix}-{invoiceDate:yyyy}-{nextId:000000}",
                    IssuedAtUtc = invoiceDate,
                    CustomerName = string.IsNullOrWhiteSpace(CustomerName) ? "Walk-in customer" : CustomerName.Trim(),
                    Customer = customer,
                    CustomerPhoneNumber = customer?.PhoneNumber,
                    CustomerGstin = !ApplyGst || string.IsNullOrWhiteSpace(CustomerGstin) ? null : CustomerGstin.Trim().ToUpperInvariant(),
                    SellerStateCode = IsStateCode(SellerStateCode) ? SellerStateCode.Trim() : string.Empty,
                    PlaceOfSupplyStateCode = IsStateCode(PlaceOfSupplyStateCode) ? PlaceOfSupplyStateCode.Trim() : string.Empty,
                    PricesIncludeGst = ApplyGst && PricesIncludeGst,
                    TaxableAmount = TaxableTotal,
                    DiscountAmount = DiscountTotal,
                    CgstAmount = CgstTotal,
                    SgstAmount = SgstTotal,
                    IgstAmount = IgstTotal,
                    GrandTotal = GrandTotal,
                    AmountPaid = customer is null ? Math.Min(AmountPaid, GrandTotal) : 0,
                    SettledAtUtc = customer is null && AmountPaid >= GrandTotal ? invoiceDate : null,
                    PaymentMode = SelectedPaymentMode
                };

                foreach (var line in Lines)
                {
                    invoice.Lines.Add(new SalesInvoiceLine
                    {
                        ProductId = line.ProductId,
                        ItemName = line.ItemName.Trim(),
                        UnitCode = line.UnitCode.Trim(),
                        HsnSac = string.IsNullOrWhiteSpace(line.HsnSac) ? null : line.HsnSac.Trim(),
                        Quantity = line.Quantity,
                        UnitPrice = line.UnitPrice,
                        DiscountPercent = line.DiscountPercent,
                        GstRatePercent = ApplyGst ? line.GstRatePercent : 0,
                        TaxableAmount = line.TaxableAmount,
                        CgstAmount = line.CgstAmount,
                        SgstAmount = line.SgstAmount,
                        IgstAmount = line.IgstAmount,
                        LineTotal = line.LineTotal
                    });

                    if (line.ProductId.HasValue)
                    {
                        database.StockMovements.Add(new StockMovement
                        {
                            ProductId = line.ProductId.Value,
                            Type = StockMovementType.Sale,
                            QuantityInBaseUnit = -line.Quantity,
                            BaseUnitCode = line.UnitCode.Trim(),
                            Reference = invoice.InvoiceNumber,
                            Notes = "Posted sales invoice",
                            OccurredAtUtc = invoiceDate
                        });
                    }
                }

                database.SalesInvoices.Add(invoice);
                if (customer is not null)
                    await CustomerAccountsService.PostAsync(database, customer, invoice,
                        PaymentRequest(invoicePaymentOperationId, AmountPaid, SelectedPaymentMode, IncludePreviousDues, UseCustomerCredit, KeepExtraAsCredit), invoiceDate);
                CustomerCreditNote? creditNote = null;
                if (invoice.GrandTotal > invoice.AmountPaid && customer is not null)
                {
                    var creditCustomer = customer;
                    creditNote = new CustomerCreditNote
                    {
                        SalesInvoice = invoice,
                        Customer = creditCustomer,
                        CustomerName = creditCustomer.Name,
                        PhoneNumber = creditCustomer.PhoneNumber ?? string.Empty,
                        AmountDue = invoice.GrandTotal - invoice.AmountPaid,
                        OriginalAmountDue = invoice.GrandTotal - invoice.AmountPaid,
                        CreatedAtUtc = invoiceDate,
                        NotificationStatus = creditCustomer.HasWhatsAppConsent ? "Pending" : "Not sent",
                        LastNotificationError = creditCustomer.HasWhatsAppConsent
                            ? null
                            : "The customer has not opted in to WhatsApp notifications."
                    };
                }

                if (creditNote is not null)
                {
                    database.CustomerCreditNotes.Add(creditNote);
                }
                await database.SaveChangesAsync();
                await transaction.CommitAsync();
                invoiceCommitted = true;
                creditNoteId = creditNote?.Id;
                invoicePaymentOperationId = Guid.NewGuid();
                LastSavedInvoiceId = invoice.Id;

                StatusMessage = ChangeDue > 0
                    ? $"Bill {invoice.InvoiceNumber} saved. Change to return: {CurrencySymbol}{ChangeDue:N2}."
                    : $"Bill {invoice.InvoiceNumber} saved.";
                if (BalanceDue > 0) StatusMessage += $" Still to pay: {MoneyText.Format(BalanceDue)}.";
                if (CreditAfterPayment > 0) StatusMessage += $" Customer credit left: {MoneyText.Format(-CreditAfterPayment)}.";
                var billSavedMessage = StatusMessage;
                Lines.Clear();
                OnPropertyChanged(nameof(HasNoLines));
                ClearCustomer();
                AmountPaid = 0;
                Recalculate();
                await NotifyInvoicePdfAsync(invoice.Id);
                await NotifyBusinessInvoiceAsync(invoice.Id);
                StatusMessage = billSavedMessage;
                await LoadDataAsync();
            }
            catch (DbUpdateException exception)
            {
                if (invoiceCommitted)
                {
                    ErrorMessage = $"Invoice was saved, but its WhatsApp credit status could not be updated. {exception.GetBaseException().Message}";
                }
                else
                {
                    await transaction.RollbackAsync();
                    ErrorMessage = $"Could not save invoice. Check that the selected products and invoice details are still valid. {exception.GetBaseException().Message}";
                }
            }
            catch (InvalidOperationException exception)
            {
                if (invoiceCommitted)
                {
                    ErrorMessage = $"Invoice was saved, but a follow-up step failed: {exception.Message}";
                }
                else
                {
                    await transaction.RollbackAsync();
                    ErrorMessage = $"Could not save invoice: {exception.Message}";
                }
            }
            catch (SqliteException exception)
            {
                if (invoiceCommitted)
                {
                    ErrorMessage = $"Invoice was saved, but a follow-up database step failed: {exception.Message}";
                }
                else
                {
                    await transaction.RollbackAsync();
                    ErrorMessage = $"Could not save the invoice to storage: {exception.Message}";
                }
            }
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        { ErrorMessage = $"Could not open invoice storage: {exception.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task RetryCreditNotificationAsync(int creditNoteId)
    {
        ErrorMessage = string.Empty;
        if (!canWrite()) { ErrorMessage = LicenseRuntime.ReadOnlyMessage; return; }
        try
        {
            await using var database = createDatabase();
            var balance = await database.CustomerCreditNotes.Where(note => note.Id == creditNoteId)
                .Select(note => (decimal?)note.AmountDue).SingleOrDefaultAsync();
            if (balance is null or <= 0)
            {
                StatusMessage = "This invoice balance is cleared or unavailable. No credit reminder was sent.";
                return;
            }
            await notifyCredit(creditNoteId);
            await LoadDataAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not update the credit notification record: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not access the credit notification record: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not retry the credit notification: {exception.Message}";
        }
    }

    private async Task SendCreditNotificationAsync(int creditNoteId)
    {
        await using var database = createDatabase();
        var note = await database.CustomerCreditNotes
            .Include(item => item.Customer)
            .Include(item => item.SalesInvoice)
            .SingleOrDefaultAsync(item => item.Id == creditNoteId);
        if (note is null)
        {
            ErrorMessage = "The credit record could not be found.";
            return;
        }

        if (note.AmountDue <= 0)
        {
            StatusMessage = "This invoice balance is cleared. No credit reminder was sent.";
            return;
        }
        var invoiceMessage = new WhatsAppCreditMessage(
            note.PhoneNumber,
            note.CustomerName,
            note.SalesInvoice?.InvoiceNumber ?? "(unknown)",
            note.SalesInvoice?.GrandTotal ?? note.OriginalAmountDue,
            note.SalesInvoice?.AmountPaid ?? 0,
            note.AmountDue);

        if (note.Customer is null || !note.Customer.HasWhatsAppConsent)
        {
            note.NotificationStatus = "Not sent";
            note.LastNotificationError = "Record the customer's WhatsApp opt-in before sending a credit notification.";
            await database.SaveChangesAsync();
            StatusMessage = $"Credit record for invoice {note.SalesInvoice?.InvoiceNumber ?? "(unknown)"} saved; no customer WhatsApp was sent because consent is missing.";
            return;
        }

        WhatsAppSendResult sendResult;
        try
        {
            if (!CustomerPhone.TryNormalize(note.PhoneNumber, out var originalPhone) ||
                !CustomerPhone.TryNormalize(note.Customer.PhoneNumber, out var currentPhone) || originalPhone != currentPhone)
            {
                note.NotificationStatus = "Not sent";
                note.LastNotificationError = "The customer's phone changed. Verify the phone and consent before sending this reminder.";
                await database.SaveChangesAsync();
                return;
            }
            note.PhoneNumber = originalPhone;
            sendResult = await sendWhatsAppMessage(invoiceMessage with { RecipientPhoneNumber = note.PhoneNumber });
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or HttpRequestException or TaskCanceledException or
                IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            note.NotificationStatus = "Failed";
            note.LastNotificationError = exception.Message.Length <= 1000
                ? exception.Message
                : exception.Message[..1000];
            note.LastNotificationAttemptAtUtc = DateTime.UtcNow;
            await database.SaveChangesAsync();
            StatusMessage = $"Credit record for invoice {note.SalesInvoice!.InvoiceNumber} is saved, but WhatsApp could not send the notification. Check settings or the error below and retry.";
            return;
        }

        note.NotificationStatus = "Accepted";
        note.WhatsAppMessageId = sendResult.MessageId;
        note.LastNotificationError = null;
        note.LastNotificationAttemptAtUtc = DateTime.UtcNow;
        await database.SaveChangesAsync();
        StatusMessage = $"WhatsApp accepted the credit notification for invoice {note.SalesInvoice!.InvoiceNumber}. This does not confirm delivery.";
    }

    private async Task NotifyBusinessInvoiceAsync(int invoiceId)
    {
        try
        {
            await using var database = createDatabase();
            var invoice = await database.SalesInvoices
                .SingleOrDefaultAsync(item => item.Id == invoiceId);
            if (invoice is null) throw new InvalidOperationException("The saved invoice could not be found.");

            var message = new WhatsAppCreditMessage(
                invoice.CustomerPhoneNumber ?? string.Empty,
                invoice.CustomerName,
                invoice.InvoiceNumber,
                invoice.GrandTotal,
                invoice.AmountPaid,
                Math.Max(0, invoice.GrandTotal - invoice.AmountPaid));
            await SendBusinessNotificationAsync(database, message, invoice.CustomerPhoneNumber);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            ErrorMessage = $"Invoice was saved, but its WhatsApp notification could not be prepared: {exception.Message}";
        }
    }

    private async Task NotifyInvoicePdfAsync(int invoiceId)
    {
        try
        {
            await using var database = createDatabase();
            var invoice = await database.SalesInvoices
                .Include(item => item.Customer)
                .Include(item => item.Lines)
                .SingleOrDefaultAsync(item => item.Id == invoiceId);
            if (invoice is null) throw new InvalidOperationException("The saved invoice could not be found.");
            if (invoice.Customer is null || !invoice.Customer.HasWhatsAppConsent) return;
            if (!CustomerPhone.TryNormalize(invoice.CustomerPhoneNumber, out var recipient) ||
                !CustomerPhone.TryNormalize(invoice.Customer.PhoneNumber, out var currentPhone) || recipient != currentPhone)
                throw new InvalidOperationException("The customer's phone changed or is invalid. Verify the phone and WhatsApp opt-in before sending the invoice.");

            var business = await database.BusinessConfigurations.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == 1);
            var address = string.Join(", ", new[]
            {
                business?.AddressLine1, business?.AddressLine2, business?.City, business?.State, business?.PostalCode
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            var balance = Math.Max(0, invoice.GrandTotal - invoice.AmountPaid);
            var payload = new WhatsAppInvoice(
                invoice.InvoiceNumber, invoice.IssuedAtUtc, invoice.CustomerName, recipient,
                invoice.CustomerGstin ?? string.Empty, invoice.SellerStateCode, invoice.PlaceOfSupplyStateCode, invoice.PricesIncludeGst,
                business?.BusinessName ?? string.Empty, business?.TradeName ?? string.Empty, address,
                business?.Gstin ?? string.Empty, business?.PhoneNumber ?? string.Empty, business?.EmailAddress ?? string.Empty,
                balance == 0 ? "Paid" : invoice.AmountPaid > 0 ? "Partially paid" : "Unpaid", invoice.PaymentMode,
                invoice.TaxableAmount, invoice.DiscountAmount, invoice.CgstAmount, invoice.SgstAmount, invoice.IgstAmount,
                invoice.GrandTotal, invoice.AmountPaid,
                invoice.Lines.OrderBy(line => line.Id).Select(line => new WhatsAppInvoiceLine(
                    line.ItemName, line.UnitCode, line.HsnSac, line.Quantity, line.UnitPrice,
                    line.DiscountPercent, line.GstRatePercent, line.TaxableAmount, line.CgstAmount,
                    line.SgstAmount, line.IgstAmount, line.LineTotal)).ToArray());
            await sendWhatsAppInvoice(payload);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            ErrorMessage = $"Invoice was saved, but the WhatsApp invoice PDF could not be sent: {exception.Message}";
        }
    }

    private async Task NotifyPaidInvoiceAsync(int invoiceId)
    {
        try
        {
            await using var database = createDatabase();
            var invoice = await database.SalesInvoices
                .Include(item => item.Customer)
                .SingleOrDefaultAsync(item => item.Id == invoiceId);
            if (invoice is null) throw new InvalidOperationException("The saved invoice could not be found.");

            var message = new WhatsAppCreditMessage(
                invoice.CustomerPhoneNumber ?? invoice.Customer?.PhoneNumber ?? string.Empty,
                invoice.CustomerName,
                invoice.InvoiceNumber,
                invoice.GrandTotal,
                invoice.AmountPaid,
                Math.Max(0, invoice.GrandTotal - invoice.AmountPaid));
            await SendCustomerNotificationAsync(
                message,
                invoice.Customer,
                invoice.CustomerPhoneNumber ?? string.Empty);
            await SendBusinessNotificationAsync(database, message, invoice.CustomerPhoneNumber);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            ErrorMessage = $"Invoice was saved, but its WhatsApp notification could not be prepared: {exception.Message}";
        }
    }

    private async Task NotifyPaymentAsync(int paymentId)
    {
        try
        {
            await using var database = createDatabase();
            var payment = await database.CustomerPayments
                .Include(item => item.Customer)
                .Include(item => item.AppliedAllocations)
                    .ThenInclude(allocation => allocation.SalesInvoice)
                .SingleOrDefaultAsync(item => item.Id == paymentId);
            if (payment is null) throw new InvalidOperationException("The saved payment could not be found.");

            var invoices = payment.AppliedAllocations
                .Select(allocation => allocation.SalesInvoice)
                .Where(invoice => invoice is not null)
                .Cast<SalesInvoice>()
                .DistinctBy(invoice => invoice.Id)
                .ToList();
            List<WhatsAppCreditMessage> messages = invoices.Count > 0
                ? invoices.Select(invoice => new WhatsAppCreditMessage(
                    payment.PhoneNumber,
                    payment.CustomerName,
                    invoice.InvoiceNumber,
                    invoice.GrandTotal,
                    invoice.AmountPaid,
                    Math.Max(0, invoice.GrandTotal - invoice.AmountPaid))).ToList()
                : [new WhatsAppCreditMessage(
                    payment.PhoneNumber,
                    payment.CustomerName,
                    payment.PaymentNumber,
                    payment.AmountReceived,
                    payment.AmountReceived,
                    0)];

            foreach (var message in messages)
            {
                await SendCustomerNotificationAsync(message, payment.Customer, payment.PhoneNumber);
                await SendBusinessNotificationAsync(database, message, payment.PhoneNumber);
            }
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            ErrorMessage = $"Payment was saved, but its WhatsApp notification could not be prepared: {exception.Message}";
        }
    }

    private async Task SendCustomerNotificationAsync(
        WhatsAppCreditMessage message,
        Customer? customer,
        string? recordedPhone)
    {
        if (customer is null || !customer.HasWhatsAppConsent) return;
        if (!CustomerPhone.TryNormalize(recordedPhone, out var savedPhone) ||
            !CustomerPhone.TryNormalize(customer.PhoneNumber, out var currentPhone) ||
            savedPhone != currentPhone)
        {
            ErrorMessage = "The customer's phone changed or is invalid. Verify the phone and consent before sending a WhatsApp notification.";
            return;
        }

        try
        {
            await sendWhatsAppMessage(message with { RecipientPhoneNumber = savedPhone });
        }
        catch (Exception exception) when (IsWhatsAppSendException(exception))
        {
            ErrorMessage = $"The record was saved, but WhatsApp could not notify the customer: {exception.Message}";
        }
    }

    private async Task SendBusinessNotificationAsync(
        HisabProDbContext database,
        WhatsAppCreditMessage message,
        string? customerPhone)
    {
        var businessPhone = await database.BusinessConfigurations
            .AsNoTracking()
            .Where(configuration => configuration.Id == 1)
            .Select(configuration => configuration.PhoneNumber)
            .SingleOrDefaultAsync();
        if (string.IsNullOrWhiteSpace(businessPhone)) return;
        if (!CustomerPhone.TryNormalize(businessPhone, out var normalizedBusinessPhone))
        {
            ErrorMessage = "The business phone number is invalid. Update it in business settings before sending WhatsApp notifications.";
            return;
        }
        if (CustomerPhone.TryNormalize(customerPhone, out var normalizedCustomerPhone) &&
            normalizedBusinessPhone == normalizedCustomerPhone)
            return;

        try
        {
            await sendWhatsAppMessage(message with { RecipientPhoneNumber = normalizedBusinessPhone });
        }
        catch (Exception exception) when (IsWhatsAppSendException(exception))
        {
            ErrorMessage = $"The record was saved, but WhatsApp could not notify the business contact: {exception.Message}";
        }
    }

    private static bool IsWhatsAppSendException(Exception exception) =>
        exception is InvalidOperationException or HttpRequestException or TaskCanceledException or
            IOException or UnauthorizedAccessException or System.Text.Json.JsonException;

    private static async Task<WhatsAppSendResult> SendWhatsAppMessageAsync(WhatsAppCreditMessage message)
    {
        using var whatsappClient = new WhatsAppInvoiceClient();
        return await whatsappClient.SendCreditMessageAsync(message);
    }

    private static async Task<WhatsAppSendResult> SendWhatsAppInvoiceAsync(WhatsAppInvoice invoice)
    {
        using var whatsappClient = new WhatsAppInvoiceClient();
        return await whatsappClient.SendInvoiceAsync(invoice);
    }

    private SalesLineViewModel NewLine()
    {
        var line = new SalesLineViewModel(OnLineChanged);
        line.RemoveCommand = new RelayCommand(() => RemoveLine(line));
        return line;
    }

    private void OnLineChanged(SalesLineViewModel line)
    {
        if (!Lines.Contains(line))
        {
            return;
        }

        Recalculate();
    }

    private void Recalculate()
    {
        var interstate = !string.IsNullOrWhiteSpace(SellerStateCode) &&
                         !string.IsNullOrWhiteSpace(PlaceOfSupplyStateCode) &&
                         !string.Equals(
                             SellerStateCode.Trim(),
                             PlaceOfSupplyStateCode.Trim(),
                             StringComparison.OrdinalIgnoreCase);

        decimal taxable = 0;
        decimal discount = 0;
        decimal cgst = 0;
        decimal sgst = 0;
        decimal igst = 0;
        decimal total = 0;

        foreach (var line in Lines)
        {
            line.IsGstEnabled = ApplyGst;
            try
            {
                var amounts = GstCalculator.CalculateLine(
                    line.Quantity,
                    line.UnitPrice,
                    line.DiscountPercent,
                    ApplyGst ? line.GstRatePercent : 0,
                    ApplyGst && PricesIncludeGst,
                    interstate);
                line.UpdateAmounts(amounts);
                taxable += amounts.TaxableAmount;
                discount += amounts.DiscountAmount;
                cgst += amounts.CgstAmount;
                sgst += amounts.SgstAmount;
                igst += amounts.IgstAmount;
                total += amounts.TotalAmount;
            }
            catch (ArgumentOutOfRangeException)
            {
                line.UpdateAmounts(new GstLineAmounts(0, 0, 0, 0, 0, 0, 0));
            }
        }

        TaxableTotal = GstCalculator.RoundCurrency(taxable);
        DiscountTotal = GstCalculator.RoundCurrency(discount);
        CgstTotal = GstCalculator.RoundCurrency(cgst);
        SgstTotal = GstCalculator.RoundCurrency(sgst);
        IgstTotal = GstCalculator.RoundCurrency(igst);
        GrandTotal = GstCalculator.RoundCurrency(total);
        NotifyCustomerAccount();
        OnPropertyChanged(nameof(TotalGst));
        OnPropertyChanged(nameof(RequiresGstStateCodes));
        OnPropertyChanged(nameof(GstClassificationHint));
    }

    private bool ValidateInvoice(out string message)
    {
        if (HasCustomerPhone && !CustomerPhone.TryNormalize(CustomerPhoneNumber, out _))
        {
            message = "Enter a 10-digit Indian phone number, or use + and the country code.";
            return false;
        }
        if (HasMultipleCustomerMatches && SelectedCustomer is null)
        {
            message = "Choose the correct customer registered to this phone number.";
            return false;
        }
        if (((HasCustomerPhone || (ApplyGst && !string.IsNullOrWhiteSpace(CustomerGstin))) && string.IsNullOrWhiteSpace(CustomerName)) || CustomerName.Trim().Length > 200)
        {
            message = "Enter the customer's name (up to 200 characters).";
            return false;
        }
        if (RequiresGstStateCodes && (!IsStateCode(SellerStateCode) || !IsStateCode(PlaceOfSupplyStateCode)))
        {
            IsGstDetailsExpanded = true;
            message = "GST is applied to invoice items. Enter both two-digit state codes under GST settings, or turn off Apply GST for a non-GST invoice. Customer GSTIN is optional.";
            return false;
        }

        if (ApplyGst && !string.IsNullOrWhiteSpace(CustomerGstin) &&
            !Regex.IsMatch(CustomerGstin.Trim(), @"^\d{2}[A-Z]{5}\d{4}[A-Z][A-Z0-9]Z[A-Z0-9]$", RegexOptions.IgnoreCase))
        {
            IsCustomerGstExpanded = true;
            message = "The customer GSTIN format appears invalid. Correct it under Customer GSTIN, leave it blank, or turn off Apply GST.";
            return false;
        }

        if (Lines.Count == 0)
        {
            message = "Add at least one invoice item.";
            return false;
        }

        if (Lines.Any(line =>
                string.IsNullOrWhiteSpace(line.ItemName) ||
                string.IsNullOrWhiteSpace(line.UnitCode) ||
                line.Quantity <= 0 ||
                line.UnitPrice < 0 ||
                line.DiscountPercent is < 0 or > 100 ||
                line.GstRatePercent < 0))
        {
            message = "Check that every line has an item name, unit, positive quantity, and valid price, discount, and GST rate.";
            return false;
        }

        if (AmountPaid < 0)
        {
            message = "Amount received must be zero or greater.";
            return false;
        }
        if (!IsCashPayment && !KeepExtraAsCredit && AmountPaid > TotalToCollect)
        {
            message = "Payment received exceeds the invoice total and selected old balance. Select Keep extra for the next purchase, or reduce Received today.";
            return false;
        }

        if (AmountPaid != GstCalculator.RoundCurrency(AmountPaid))
        {
            message = "Amount received can have at most two decimal places.";
            return false;
        }

        if (KeepExtraAsCredit && !HasValidCustomerPhone)
        {
            message = "Enter the customer's phone and name before keeping extra money for the next purchase.";
            return false;
        }
        if (SelectedPaymentMode == "Credit" && AmountPaid > 0)
        {
            message = "Choose Cash, UPI, Card or Bank transfer for money received.";
            return false;
        }
        if (BalanceDue > 0 && !HasCustomerPhone)
        {
            message = "Enter the customer's phone and name to track the unpaid balance. New customers can be saved here.";
            return false;
        }

        if (GrandTotal <= 0)
        {
            message = "Invoice total must be greater than zero.";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private static bool IsStateCode(string value) =>
        value.Trim().Length == 2 &&
        value.Trim().All(character => character is >= '0' and <= '9');
}
