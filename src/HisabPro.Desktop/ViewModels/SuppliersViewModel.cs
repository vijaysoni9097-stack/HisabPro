using System.Collections.ObjectModel;
using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Purchasing;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record SupplierRow(
    int Id,
    string FirmName,
    string OwnerName,
    string? Gstin,
    string? PhoneNumber,
    string? EmailAddress,
    string AddressSummary,
    string? StateCode,
    bool IsActive)
{
    public string ContactSummary => string.Join(" · ",
        new[] { PhoneNumber, EmailAddress }.Where(value => !string.IsNullOrWhiteSpace(value)));
    public bool IsArchived => !IsActive;
}

public partial class SuppliersViewModel : ObservableObject
{
    private int? editingSupplierId;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private SupplierRow? selectedSupplier;

    [ObservableProperty]
    private string firmName = string.Empty;

    [ObservableProperty]
    private string ownerName = string.Empty;

    [ObservableProperty]
    private string gstin = string.Empty;

    [ObservableProperty]
    private string phoneNumber = string.Empty;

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
    private string notes = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool isEditing;

    [ObservableProperty]
    private int activeSupplierCount;

    [ObservableProperty]
    private int gstRegisteredCount;

    public ObservableCollection<SupplierRow> Suppliers { get; } = [];
    public ObservableCollection<SupplierRow> FilteredSuppliers { get; } = [];
    public bool HasNoSuppliers => FilteredSuppliers.Count == 0;
    public bool HasSelectedSupplier => SelectedSupplier is not null;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public string FormTitle => IsEditing ? "Edit supplier" : "Add a supplier";
    public string SaveButtonText => IsEditing ? "Save changes" : "Add supplier";
    public string SupplierStatusActionText => SelectedSupplier?.IsActive == true
        ? "Archive supplier"
        : "Reactivate supplier";

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedSupplierChanged(SupplierRow? value)
    {
        OnPropertyChanged(nameof(HasSelectedSupplier));
        OnPropertyChanged(nameof(SupplierStatusActionText));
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
            var supplierEntities = await database.Suppliers
                .AsNoTracking()
                .OrderBy(supplier => supplier.FirmName)
                .ToListAsync();
            var suppliers = supplierEntities.Select(supplier => new SupplierRow(
                    supplier.Id,
                    supplier.FirmName,
                    supplier.OwnerName ?? string.Empty,
                    supplier.Gstin,
                    supplier.PhoneNumber,
                    supplier.EmailAddress,
                    string.Join(", ", new[]
                    {
                        supplier.AddressLine1,
                        supplier.AddressLine2,
                        supplier.City,
                        supplier.State,
                        supplier.PostalCode
                    }.Where(part => part != null && part != "")),
                    supplier.StateCode,
                    supplier.IsActive))
                .ToList();

            Suppliers.Clear();
            foreach (var supplier in suppliers)
            {
                Suppliers.Add(supplier);
            }

            ActiveSupplierCount = suppliers.Count(supplier => supplier.IsActive);
            GstRegisteredCount = suppliers.Count(supplier => supplier.IsActive && !string.IsNullOrEmpty(supplier.Gstin));
            if (SelectedSupplier is not null)
            {
                SelectedSupplier = suppliers.FirstOrDefault(supplier => supplier.Id == SelectedSupplier.Id);
            }
            ApplyFilter();
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load suppliers from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load suppliers: {exception.Message}";
        }
    }

    [RelayCommand]
    private void StartNewSupplier()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        IsEditing = false;
        editingSupplierId = null;
        SelectedSupplier = null;
        ResetForm();
    }

    [RelayCommand]
    private async Task EditSelectedSupplierAsync()
    {
        ErrorMessage = string.Empty;
        if (SelectedSupplier is null)
        {
            ErrorMessage = "Select a supplier from the directory first.";
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var supplier = await database.Suppliers.AsNoTracking()
                .SingleAsync(item => item.Id == SelectedSupplier.Id);
            editingSupplierId = supplier.Id;
            IsEditing = true;
            FirmName = supplier.FirmName;
            OwnerName = supplier.OwnerName ?? string.Empty;
            Gstin = supplier.Gstin ?? string.Empty;
            PhoneNumber = supplier.PhoneNumber ?? string.Empty;
            AlternatePhoneNumber = supplier.AlternatePhoneNumber ?? string.Empty;
            EmailAddress = supplier.EmailAddress ?? string.Empty;
            AddressLine1 = supplier.AddressLine1 ?? string.Empty;
            AddressLine2 = supplier.AddressLine2 ?? string.Empty;
            City = supplier.City ?? string.Empty;
            State = supplier.State ?? string.Empty;
            StateCode = supplier.StateCode ?? string.Empty;
            PostalCode = supplier.PostalCode ?? string.Empty;
            Notes = supplier.Notes ?? string.Empty;
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load supplier details: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load supplier details: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveSupplierAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (!ValidateSupplier(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var normalizedGstin = NormalizeOptional(Gstin)?.ToUpperInvariant();
            var currentId = IsEditing ? editingSupplierId : null;
            if (normalizedGstin is not null && await database.Suppliers.AnyAsync(supplier =>
                    supplier.Gstin != null &&
                    supplier.Gstin.ToUpper() == normalizedGstin &&
                    (currentId == null || supplier.Id != currentId)))
            {
                ErrorMessage = "A supplier with this GSTIN is already in the directory.";
                return;
            }

            Supplier supplier;
            if (currentId.HasValue)
            {
                supplier = await database.Suppliers.SingleAsync(item => item.Id == currentId.Value);
            }
            else
            {
                supplier = new Supplier { FirmName = FirmName.Trim() };
                database.Suppliers.Add(supplier);
            }

            supplier.FirmName = FirmName.Trim();
            supplier.OwnerName = NormalizeOptional(OwnerName);
            supplier.Gstin = normalizedGstin;
            supplier.PhoneNumber = NormalizeOptional(PhoneNumber);
            supplier.AlternatePhoneNumber = NormalizeOptional(AlternatePhoneNumber);
            supplier.EmailAddress = NormalizeOptional(EmailAddress)?.ToLowerInvariant();
            supplier.AddressLine1 = NormalizeOptional(AddressLine1);
            supplier.AddressLine2 = NormalizeOptional(AddressLine2);
            supplier.City = NormalizeOptional(City);
            supplier.State = NormalizeOptional(State);
            supplier.StateCode = NormalizeOptional(StateCode);
            supplier.PostalCode = NormalizeOptional(PostalCode);
            supplier.Notes = NormalizeOptional(Notes);

            await database.SaveChangesAsync();
            var savedName = supplier.FirmName;
            var wasEditing = IsEditing;
            ResetForm();
            IsEditing = false;
            editingSupplierId = null;
            SelectedSupplier = null;
            StatusMessage = $"Supplier “{savedName}” {(wasEditing ? "updated" : "added")}.";
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not save supplier. Check that the GSTIN is unique. {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not save supplier to storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not save supplier: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task ToggleSupplierStatusAsync()
    {
        ErrorMessage = string.Empty;
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (SelectedSupplier is null)
        {
            ErrorMessage = "Select a supplier from the directory first.";
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var supplier = await database.Suppliers.SingleAsync(item => item.Id == SelectedSupplier.Id);
            supplier.IsActive = !supplier.IsActive;
            await database.SaveChangesAsync();
            StatusMessage = $"Supplier “{supplier.FirmName}” {(supplier.IsActive ? "reactivated" : "archived")}.";
            await LoadAsync();
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not update supplier: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not update supplier in storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not update supplier: {exception.Message}";
        }
    }

    private bool ValidateSupplier(out string message)
    {
        if (string.IsNullOrWhiteSpace(FirmName) || FirmName.Trim().Length > 200)
        {
            message = "Enter the firm name (up to 200 characters).";
            return false;
        }

        if (OwnerName.Trim().Length > 200)
        {
            message = "Owner/contact name must be 200 characters or fewer.";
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

        message = string.Empty;
        return true;
    }

    private void ApplyFilter()
    {
        var term = SearchText.Trim();
        var filtered = Suppliers.Where(supplier =>
                string.IsNullOrEmpty(term) ||
                supplier.FirmName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                supplier.OwnerName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (supplier.Gstin?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (supplier.PhoneNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                supplier.AddressSummary.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();

        FilteredSuppliers.Clear();
        foreach (var supplier in filtered)
        {
            FilteredSuppliers.Add(supplier);
        }
        OnPropertyChanged(nameof(HasNoSuppliers));
    }

    private void ResetForm()
    {
        FirmName = string.Empty;
        OwnerName = string.Empty;
        Gstin = string.Empty;
        PhoneNumber = string.Empty;
        AlternatePhoneNumber = string.Empty;
        EmailAddress = string.Empty;
        AddressLine1 = string.Empty;
        AddressLine2 = string.Empty;
        City = string.Empty;
        State = string.Empty;
        StateCode = string.Empty;
        PostalCode = string.Empty;
        Notes = string.Empty;
    }

    private static string? NormalizeOptional(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
