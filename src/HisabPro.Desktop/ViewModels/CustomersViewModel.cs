using System.Collections.ObjectModel;
using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record CustomerRow(
    int Id,
    string Name,
    string ContactPerson,
    string? Gstin,
    string? PhoneNumber,
    string? EmailAddress,
    string AddressSummary,
    string? StateCode,
    decimal CreditLimit,
    bool HasWhatsAppConsent,
    bool IsActive)
{
    public bool IsArchived => !IsActive;
}

public partial class CustomersViewModel : ObservableObject
{
    private int? editingCustomerId;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private CustomerRow? selectedCustomer;

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private string contactPerson = string.Empty;

    [ObservableProperty]
    private string gstin = string.Empty;

    [ObservableProperty]
    private string phoneNumber = string.Empty;

    [ObservableProperty]
    private bool hasWhatsAppConsent;

    [ObservableProperty]
    private string alternatePhoneNumber = string.Empty;

    [ObservableProperty]
    private string emailAddress = string.Empty;

    [ObservableProperty]
    private string addressLine1 = string.Empty;

    [ObservableProperty]
    private string addressLine2 = string.Empty;

    [ObservableProperty]
    private string city = string.Empty;

    [ObservableProperty]
    private string state = string.Empty;

    [ObservableProperty]
    private string stateCode = string.Empty;

    [ObservableProperty]
    private string postalCode = string.Empty;

    [ObservableProperty]
    private decimal creditLimit;

    [ObservableProperty]
    private string notes = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool isEditing;

    [ObservableProperty]
    private int activeCustomerCount;

    [ObservableProperty]
    private int gstRegisteredCount;

    public ObservableCollection<CustomerRow> Customers { get; } = [];
    public ObservableCollection<CustomerRow> FilteredCustomers { get; } = [];
    public bool HasNoCustomers => FilteredCustomers.Count == 0;
    public bool HasSelectedCustomer => SelectedCustomer is not null;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public string FormTitle => IsEditing ? "Edit customer" : "Add a customer";
    public string SaveButtonText => IsEditing ? "Save changes" : "Add customer";
    public string CustomerStatusActionText => SelectedCustomer?.IsActive == true
        ? "Archive customer"
        : "Reactivate customer";

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedCustomerChanged(CustomerRow? value)
    {
        OnPropertyChanged(nameof(HasSelectedCustomer));
        OnPropertyChanged(nameof(CustomerStatusActionText));
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(FormTitle));
        OnPropertyChanged(nameof(SaveButtonText));
    }

    public async Task LoadAsync()
    {
        ErrorMessage = string.Empty;
        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var entities = await database.Customers.AsNoTracking()
                .OrderBy(customer => customer.Name)
                .ToListAsync();
            var rows = entities.Select(customer => new CustomerRow(
                customer.Id,
                customer.Name,
                customer.ContactPerson ?? string.Empty,
                customer.Gstin,
                customer.PhoneNumber,
                customer.EmailAddress,
                string.Join(", ", new[]
                {
                    customer.AddressLine1,
                    customer.AddressLine2,
                    customer.City,
                    customer.State,
                    customer.PostalCode
                }.Where(part => !string.IsNullOrWhiteSpace(part))),
                customer.StateCode,
                customer.CreditLimit,
                customer.HasWhatsAppConsent,
                customer.IsActive)).ToList();

            Customers.Clear();
            foreach (var row in rows)
            {
                Customers.Add(row);
            }

            ActiveCustomerCount = rows.Count(customer => customer.IsActive);
            GstRegisteredCount = rows.Count(customer => customer.IsActive && !string.IsNullOrEmpty(customer.Gstin));
            if (SelectedCustomer is not null)
            {
                SelectedCustomer = rows.FirstOrDefault(customer => customer.Id == SelectedCustomer.Id);
            }
            ApplyFilter();
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load customers from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load customers: {exception.Message}";
        }
    }

    [RelayCommand]
    private void StartNewCustomer()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        IsEditing = false;
        editingCustomerId = null;
        SelectedCustomer = null;
        ResetForm();
    }

    [RelayCommand]
    private async Task EditSelectedCustomerAsync()
    {
        ErrorMessage = string.Empty;
        if (SelectedCustomer is null)
        {
            ErrorMessage = "Select a customer from the directory first.";
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var customer = await database.Customers.AsNoTracking()
                .SingleAsync(item => item.Id == SelectedCustomer.Id);
            editingCustomerId = customer.Id;
            IsEditing = true;
            Name = customer.Name;
            ContactPerson = customer.ContactPerson ?? string.Empty;
            Gstin = customer.Gstin ?? string.Empty;
            PhoneNumber = customer.PhoneNumber ?? string.Empty;
            HasWhatsAppConsent = customer.HasWhatsAppConsent;
            AlternatePhoneNumber = customer.AlternatePhoneNumber ?? string.Empty;
            EmailAddress = customer.EmailAddress ?? string.Empty;
            AddressLine1 = customer.AddressLine1 ?? string.Empty;
            AddressLine2 = customer.AddressLine2 ?? string.Empty;
            City = customer.City ?? string.Empty;
            State = customer.State ?? string.Empty;
            StateCode = customer.StateCode ?? string.Empty;
            PostalCode = customer.PostalCode ?? string.Empty;
            CreditLimit = customer.CreditLimit;
            Notes = customer.Notes ?? string.Empty;
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load customer details: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load customer details: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveCustomerAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (!ValidateCustomer(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var normalizedGstin = NormalizeOptional(Gstin)?.ToUpperInvariant();
            var currentId = IsEditing ? editingCustomerId : null;
            if (normalizedGstin is not null && await database.Customers.AnyAsync(customer =>
                    customer.Gstin != null &&
                    customer.Gstin.ToUpper() == normalizedGstin &&
                    (currentId == null || customer.Id != currentId)))
            {
                ErrorMessage = "A customer with this GSTIN is already in the directory.";
                return;
            }

            Customer customer;
            if (currentId.HasValue)
            {
                customer = await database.Customers.SingleAsync(item => item.Id == currentId.Value);
            }
            else
            {
                customer = new Customer { Name = Name.Trim() };
                database.Customers.Add(customer);
            }

            customer.Name = Name.Trim();
            customer.ContactPerson = NormalizeOptional(ContactPerson);
            customer.Gstin = normalizedGstin;
            customer.PhoneNumber = NormalizeOptional(PhoneNumber);
            customer.HasWhatsAppConsent = HasWhatsAppConsent;
            customer.AlternatePhoneNumber = NormalizeOptional(AlternatePhoneNumber);
            customer.EmailAddress = NormalizeOptional(EmailAddress)?.ToLowerInvariant();
            customer.AddressLine1 = NormalizeOptional(AddressLine1);
            customer.AddressLine2 = NormalizeOptional(AddressLine2);
            customer.City = NormalizeOptional(City);
            customer.State = NormalizeOptional(State);
            customer.StateCode = NormalizeOptional(StateCode);
            customer.PostalCode = NormalizeOptional(PostalCode);
            customer.CreditLimit = CreditLimit;
            customer.Notes = NormalizeOptional(Notes);
            await database.SaveChangesAsync();

            var savedName = customer.Name;
            var wasEditing = IsEditing;
            ResetForm();
            IsEditing = false;
            editingCustomerId = null;
            SelectedCustomer = null;
            StatusMessage = $"Customer “{savedName}” {(wasEditing ? "updated" : "added")}.";
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not save customer. Check that the GSTIN is unique. {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not save customer to storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not save customer: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task ToggleCustomerStatusAsync()
    {
        ErrorMessage = string.Empty;
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (SelectedCustomer is null)
        {
            ErrorMessage = "Select a customer from the directory first.";
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var customer = await database.Customers.SingleAsync(item => item.Id == SelectedCustomer.Id);
            customer.IsActive = !customer.IsActive;
            await database.SaveChangesAsync();
            StatusMessage = $"Customer “{customer.Name}” {(customer.IsActive ? "reactivated" : "archived")}.";
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not update customer: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not update customer in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not update customer: {exception.Message}";
        }
    }

    private bool ValidateCustomer(out string message)
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > 200)
        {
            message = "Enter the customer or business name (up to 200 characters).";
            return false;
        }

        if (ContactPerson.Trim().Length > 200)
        {
            message = "Contact person must be 200 characters or fewer.";
            return false;
        }

        if (Gstin.Trim().Length > 15 ||
            (Gstin.Trim().Length > 0 &&
             (Gstin.Trim().Length != 15 || !Gstin.Trim().All(char.IsLetterOrDigit))))
        {
            message = "Enter a 15-character GSTIN or leave the field blank.";
            return false;
        }

        if (PhoneNumber.Trim().Length > 30 || AlternatePhoneNumber.Trim().Length > 30)
        {
            message = "Phone numbers must be 30 characters or fewer.";
            return false;
        }

        if (EmailAddress.Trim().Length > 254)
        {
            message = "Email address must be 254 characters or fewer.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(EmailAddress))
        {
            try
            {
                _ = new MailAddress(EmailAddress.Trim());
            }
            catch (FormatException)
            {
                message = "Enter a valid email address.";
                return false;
            }
        }

        if (new[] { AddressLine1, AddressLine2 }.Any(value => value.Trim().Length > 200) ||
            City.Trim().Length > 100 ||
            State.Trim().Length > 100 ||
            PostalCode.Trim().Length > 12 ||
            Notes.Trim().Length > 1000)
        {
            message = "One or more address or notes fields exceed the allowed length.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(StateCode) &&
            (StateCode.Trim().Length != 2 || !StateCode.Trim().All(char.IsDigit)))
        {
            message = "State code must contain two digits.";
            return false;
        }

        if (CreditLimit < 0)
        {
            message = "Credit limit cannot be negative.";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private void ApplyFilter()
    {
        var term = SearchText.Trim();
        var filtered = Customers.Where(customer =>
                string.IsNullOrEmpty(term) ||
                customer.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                customer.ContactPerson.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (customer.Gstin?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (customer.PhoneNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                customer.AddressSummary.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();

        FilteredCustomers.Clear();
        foreach (var customer in filtered)
        {
            FilteredCustomers.Add(customer);
        }
        OnPropertyChanged(nameof(HasNoCustomers));
    }

    private void ResetForm()
    {
        Name = string.Empty;
        ContactPerson = string.Empty;
        Gstin = string.Empty;
        PhoneNumber = string.Empty;
        HasWhatsAppConsent = false;
        AlternatePhoneNumber = string.Empty;
        EmailAddress = string.Empty;
        AddressLine1 = string.Empty;
        AddressLine2 = string.Empty;
        City = string.Empty;
        State = string.Empty;
        StateCode = string.Empty;
        PostalCode = string.Empty;
        CreditLimit = 0;
        Notes = string.Empty;
    }

    private static string? NormalizeOptional(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
