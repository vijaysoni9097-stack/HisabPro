using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record CustomerDirectoryRow(
    int Id,
    string Name,
    string? ContactPerson,
    string? Gstin,
    string? PhoneNumber,
    string? AlternatePhoneNumber,
    string? EmailAddress,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? State,
    string? StateCode,
    string? PostalCode,
    decimal CreditLimit,
    string? Notes,
    bool HasWhatsAppConsent,
    bool IsActive,
    DateTime CreatedAtUtc,
    int SalesCount)
{
    public string SalesCountLabel => SalesCount == 1 ? "1 sale" : $"{SalesCount} sales";
    public string AddressSummary => string.Join(", ", new[]
    {
        AddressLine1, AddressLine2, City, State, PostalCode
    }.Where(part => !string.IsNullOrWhiteSpace(part)));
    public string StatusLabel => IsActive ? "Active" : "Archived";
    public string WhatsAppConsentLabel => HasWhatsAppConsent ? "Yes" : "No";
    public string CreatedLabel => CreatedAtUtc.ToLocalTime().ToString("d MMM yyyy");
    public bool HasContactPerson => !string.IsNullOrWhiteSpace(ContactPerson);
    public bool HasPhoneNumber => !string.IsNullOrWhiteSpace(PhoneNumber);
    public bool HasAlternatePhoneNumber => !string.IsNullOrWhiteSpace(AlternatePhoneNumber);
    public bool HasEmailAddress => !string.IsNullOrWhiteSpace(EmailAddress);
    public bool HasGstin => !string.IsNullOrWhiteSpace(Gstin);
    public bool HasAddress => !string.IsNullOrWhiteSpace(AddressSummary);
    public bool HasStateCode => !string.IsNullOrWhiteSpace(StateCode);
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool HasContactOrTaxDetails => HasContactPerson || HasPhoneNumber ||
        HasAlternatePhoneNumber || HasEmailAddress || HasGstin || HasStateCode;
}

public sealed record CustomerSaleLineRow(
    string ItemName,
    string UnitCode,
    string? HsnSac,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal GstRatePercent,
    decimal TaxableAmount,
    decimal CgstAmount,
    decimal SgstAmount,
    decimal IgstAmount,
    decimal LineTotal)
{
    public bool HasHsnSac => !string.IsNullOrWhiteSpace(HsnSac);
    public bool HasDiscount => DiscountPercent > 0;
    public string QuantitySummary => $"{Quantity:0.####} {UnitCode}";
    public string RateSummary => $"Rate: ₹{UnitPrice:#,##0.00}";
    public string DiscountSummary => $"{DiscountPercent:0.###}% discount";
}

public sealed record CustomerSalesHistoryRow(
    int Id,
    string InvoiceNumber,
    DateTime IssuedAtUtc,
    string CustomerName,
    string? CustomerPhoneNumber,
    string? CustomerGstin,
    string PaymentMode,
    string SellerStateCode,
    string PlaceOfSupplyStateCode,
    bool PricesIncludeGst,
    decimal TaxableAmount,
    decimal DiscountAmount,
    decimal CgstAmount,
    decimal SgstAmount,
    decimal IgstAmount,
    decimal GrandTotal,
    decimal AmountPaid,
    DateTime? SettledAtUtc,
    IReadOnlyList<CustomerSaleLineRow> Lines)
{
    public string DateLabel => IssuedAtUtc.ToLocalTime().ToString("d MMM yyyy");
    public decimal BalanceDue => Math.Max(0, GrandTotal - AmountPaid);
    public decimal TotalGst => CgstAmount + SgstAmount + IgstAmount;
    public string PaymentStatus => BalanceDue == 0 ? "Paid" : AmountPaid > 0 ? "Part paid" : "Unpaid";
    public string PriceBasis => PricesIncludeGst ? "Item prices included GST." : "GST was added to item prices.";
    public string ClearanceLabel => SettledAtUtc is DateTime settled
        ? $"Cleared {settled.ToLocalTime():d MMM yyyy HH:mm}"
        : BalanceDue > 0 ? "Payment pending" : "Payment date not recorded";
    public bool HasLines => Lines.Count > 0;
    public bool HasCustomerPhone => !string.IsNullOrWhiteSpace(CustomerPhoneNumber);
    public bool HasCustomerGstin => !string.IsNullOrWhiteSpace(CustomerGstin);
}

public partial class CustomersViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private Dictionary<string, int?> customerIdsByPhone = [];
    private int salesHistoryRequest;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private CustomerDirectoryRow? selectedCustomer;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private bool isLoadingSalesHistory;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string salesHistoryErrorMessage = string.Empty;

    public ObservableCollection<CustomerDirectoryRow> Customers { get; } = [];
    public ObservableCollection<CustomerDirectoryRow> FilteredCustomers { get; } = [];
    public ObservableCollection<CustomerSalesHistoryRow> SalesHistory { get; } = [];
    public bool HasSelectedCustomer => SelectedCustomer is not null;
    public bool HasNoCustomers => FilteredCustomers.Count == 0;
    public bool ShowCustomerEmptyState => !IsLoading && !HasError && HasNoCustomers;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasSalesHistoryError => !string.IsNullOrWhiteSpace(SalesHistoryErrorMessage);
    public bool HasSalesHistory => SalesHistory.Count > 0;
    public bool ShowSalesHistoryEmptyState =>
        !IsLoadingSalesHistory && !HasSalesHistoryError && !HasSalesHistory;
    public string EmptyCustomersMessage => Customers.Count == 0
        ? "No customers have been saved yet."
        : "No customers match your search.";
    public string CustomerCountSummary => Customers.Count == 1 ? "1 customer" : $"{Customers.Count} customers";
    public string EmptySalesHistoryMessage => SelectedCustomer is null
        ? "Select a customer to see their sales."
        : "No sales invoices were found for this customer.";

    public CustomersViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }

    public CustomersViewModel(Func<HisabProDbContext> createDatabase) =>
        this.createDatabase = createDatabase;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowCustomerEmptyState));

    partial void OnIsLoadingSalesHistoryChanged(bool value) =>
        OnPropertyChanged(nameof(ShowSalesHistoryEmptyState));

    partial void OnSelectedCustomerChanged(CustomerDirectoryRow? value) =>
        OnPropertyChanged(nameof(HasSelectedCustomer));

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowCustomerEmptyState));
    }

    partial void OnSalesHistoryErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasSalesHistoryError));
        OnPropertyChanged(nameof(ShowSalesHistoryEmptyState));
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            await using var database = createDatabase();
            var customers = await database.Customers.AsNoTracking()
                .OrderBy(customer => customer.Name)
                .ToListAsync();
            customerIdsByPhone = BuildCustomerIdsByPhone(customers);
            var sales = await database.SalesInvoices.AsNoTracking()
                .Select(invoice => new
                {
                    invoice.CustomerId,
                    invoice.CustomerPhoneNumber
                })
                .ToListAsync();
            var summaries = sales.Select(invoice => ResolveCustomerId(invoice.CustomerId, invoice.CustomerPhoneNumber))
                .Where(customerId => customerId.HasValue)
                .GroupBy(customerId => customerId!.Value)
                .ToDictionary(group => group.Key, group => group.Count());
            var selectedId = SelectedCustomer?.Id;
            Customers.Clear();
            foreach (var customer in customers)
            {
                var summary = summaries.GetValueOrDefault(customer.Id);
                Customers.Add(new CustomerDirectoryRow(
                    customer.Id,
                    customer.Name,
                    customer.ContactPerson,
                    customer.Gstin,
                    customer.PhoneNumber,
                    customer.AlternatePhoneNumber,
                    customer.EmailAddress,
                    customer.AddressLine1,
                    customer.AddressLine2,
                    customer.City,
                    customer.State,
                    customer.StateCode,
                    customer.PostalCode,
                    customer.CreditLimit,
                    customer.Notes,
                    customer.HasWhatsAppConsent,
                    customer.IsActive,
                    customer.CreatedAtUtc,
                    summary));
            }

            ApplyFilter(selectedId);
            OnPropertyChanged(nameof(CustomerCountSummary));
            OnPropertyChanged(nameof(EmptyCustomersMessage));
            OnPropertyChanged(nameof(ShowCustomerEmptyState));
            await SelectCustomerAsync(SelectedCustomer);
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load customers from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load customers: {exception.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SelectCustomerAsync(CustomerDirectoryRow? customer)
    {
        SelectedCustomer = customer;
        var request = ++salesHistoryRequest;
        SalesHistory.Clear();
        SalesHistoryErrorMessage = string.Empty;
        OnPropertyChanged(nameof(HasSalesHistory));
        OnPropertyChanged(nameof(EmptySalesHistoryMessage));
        OnPropertyChanged(nameof(ShowSalesHistoryEmptyState));
        IsLoadingSalesHistory = customer is not null;
        if (customer is null)
        {
            return;
        }

        try
        {
            await using var database = createDatabase();
            var candidates = await database.SalesInvoices.AsNoTracking()
                .Where(invoice => invoice.CustomerId == customer.Id ||
                    (invoice.CustomerId == null && invoice.CustomerPhoneNumber != null))
                .Include(invoice => invoice.Lines)
                .OrderByDescending(invoice => invoice.IssuedAtUtc)
                .ThenByDescending(invoice => invoice.Id)
                .ToListAsync();
            if (request != salesHistoryRequest)
            {
                return;
            }

            var invoices = candidates
                .Where(invoice => ResolveCustomerId(invoice.CustomerId, invoice.CustomerPhoneNumber) == customer.Id)
                .ToList();
            foreach (var invoice in invoices)
            {
                SalesHistory.Add(new CustomerSalesHistoryRow(
                    invoice.Id,
                    invoice.InvoiceNumber,
                    invoice.IssuedAtUtc,
                    invoice.CustomerName,
                    invoice.CustomerPhoneNumber,
                    invoice.CustomerGstin,
                    invoice.PaymentMode,
                    invoice.SellerStateCode,
                    invoice.PlaceOfSupplyStateCode,
                    invoice.PricesIncludeGst,
                    invoice.TaxableAmount,
                    invoice.DiscountAmount,
                    invoice.CgstAmount,
                    invoice.SgstAmount,
                    invoice.IgstAmount,
                    invoice.GrandTotal,
                    invoice.AmountPaid,
                    invoice.SettledAtUtc,
                    invoice.Lines.Select(line => new CustomerSaleLineRow(
                        line.ItemName,
                        line.UnitCode,
                        line.HsnSac,
                        line.Quantity,
                        line.UnitPrice,
                        line.DiscountPercent,
                        line.GstRatePercent,
                        line.TaxableAmount,
                        line.CgstAmount,
                        line.SgstAmount,
                        line.IgstAmount,
                        line.LineTotal)).ToList()));
            }

            OnPropertyChanged(nameof(HasSalesHistory));
            OnPropertyChanged(nameof(EmptySalesHistoryMessage));
        }
        catch (SqliteException exception)
        {
            if (request == salesHistoryRequest)
            {
                SalesHistoryErrorMessage = $"Could not load this customer's sales history from storage: {exception.Message}";
            }
        }
        catch (InvalidOperationException exception)
        {
            if (request == salesHistoryRequest)
            {
                SalesHistoryErrorMessage = $"Could not load this customer's sales history: {exception.Message}";
            }
        }
        finally
        {
            if (request == salesHistoryRequest)
            {
                IsLoadingSalesHistory = false;
                OnPropertyChanged(nameof(EmptySalesHistoryMessage));
            }
        }
    }

    private void ApplyFilter(int? selectedId = null)
    {
        selectedId ??= SelectedCustomer?.Id;
        var term = SearchText.Trim();
        var customers = Customers.Where(customer =>
                term.Length == 0 ||
                customer.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (customer.PhoneNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (customer.AlternatePhoneNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        FilteredCustomers.Clear();
        foreach (var customer in customers)
        {
            FilteredCustomers.Add(customer);
        }

        SelectedCustomer = selectedId is int id
            ? FilteredCustomers.FirstOrDefault(customer => customer.Id == id)
            : null;
        OnPropertyChanged(nameof(HasNoCustomers));
        OnPropertyChanged(nameof(EmptyCustomersMessage));
        OnPropertyChanged(nameof(ShowCustomerEmptyState));
    }

    private static Dictionary<string, int?> BuildCustomerIdsByPhone(IEnumerable<Customer> customers)
    {
        var customerIds = new Dictionary<string, int?>(StringComparer.Ordinal);
        foreach (var customer in customers)
        {
            AddPhone(customer.PhoneNumber, customer.Id, customerIds);
            AddPhone(customer.AlternatePhoneNumber, customer.Id, customerIds);
        }

        return customerIds;
    }

    private static void AddPhone(string? phoneNumber, int customerId, IDictionary<string, int?> customerIds)
    {
        if (!CustomerPhone.TryNormalize(phoneNumber, out var normalized))
        {
            return;
        }

        if (!customerIds.TryAdd(normalized, customerId) && customerIds[normalized] != customerId)
        {
            customerIds[normalized] = null;
        }
    }

    private int? ResolveCustomerId(int? customerId, string? phoneNumber)
    {
        if (customerId is int linkedCustomerId)
        {
            return linkedCustomerId;
        }

        return CustomerPhone.TryNormalize(phoneNumber, out var normalized) &&
            customerIdsByPhone.TryGetValue(normalized, out var phoneOwner)
                ? phoneOwner
                : null;
    }
}
