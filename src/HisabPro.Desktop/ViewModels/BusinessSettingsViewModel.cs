using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Core.Business;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public partial class BusinessSettingsViewModel : ObservableObject
{
    private const int ConfigurationId = 1;

    [ObservableProperty]
    private string businessName = string.Empty;

    [ObservableProperty]
    private string tradeName = string.Empty;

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
    private int financialYearStartMonth = 4;

    [ObservableProperty]
    private string salesInvoicePrefix = "HP";

    [ObservableProperty]
    private string purchaseNumberPrefix = "PUR";

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public string[] FinancialYearMonths { get; } =
    [
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    ];

    public string SelectedFinancialYearMonth
    {
        get => FinancialYearMonths[FinancialYearStartMonth - 1];
        set
        {
            var month = Array.IndexOf(FinancialYearMonths, value) + 1;
            if (month is < 1 or > 12 || FinancialYearStartMonth == month)
            {
                return;
            }

            FinancialYearStartMonth = month;
            OnPropertyChanged();
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public string AddressPreview => string.Join(", ",
        new[] { AddressLine1, AddressLine2, City, State, PostalCode }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    public string GstRegistrationSummary => string.IsNullOrWhiteSpace(Gstin)
        ? "GST details not entered"
        : $"GSTIN {Gstin.Trim().ToUpperInvariant()}";

    partial void OnFinancialYearStartMonthChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedFinancialYearMonth));
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnAddressLine1Changed(string value) => OnPropertyChanged(nameof(AddressPreview));
    partial void OnAddressLine2Changed(string value) => OnPropertyChanged(nameof(AddressPreview));
    partial void OnCityChanged(string value) => OnPropertyChanged(nameof(AddressPreview));
    partial void OnStateChanged(string value) => OnPropertyChanged(nameof(AddressPreview));
    partial void OnPostalCodeChanged(string value) => OnPropertyChanged(nameof(AddressPreview));
    partial void OnGstinChanged(string value) => OnPropertyChanged(nameof(GstRegistrationSummary));

    public async Task LoadAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var settings = await database.BusinessConfigurations.AsNoTracking()
                .SingleOrDefaultAsync(configuration => configuration.Id == ConfigurationId);
            if (settings is null)
            {
                ResetForm();
                return;
            }

            BusinessName = settings.BusinessName;
            TradeName = settings.TradeName ?? string.Empty;
            OwnerName = settings.OwnerName ?? string.Empty;
            Gstin = settings.Gstin ?? string.Empty;
            PhoneNumber = settings.PhoneNumber ?? string.Empty;
            AlternatePhoneNumber = settings.AlternatePhoneNumber ?? string.Empty;
            EmailAddress = settings.EmailAddress ?? string.Empty;
            AddressLine1 = settings.AddressLine1 ?? string.Empty;
            AddressLine2 = settings.AddressLine2 ?? string.Empty;
            City = settings.City ?? string.Empty;
            State = settings.State ?? string.Empty;
            StateCode = settings.StateCode ?? string.Empty;
            PostalCode = settings.PostalCode ?? string.Empty;
            FinancialYearStartMonth = settings.FinancialYearStartMonth;
            SalesInvoicePrefix = settings.SalesInvoicePrefix;
            PurchaseNumberPrefix = settings.PurchaseNumberPrefix;
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not load business settings from storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not load business settings: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            return;
        }
        if (!Validate(out var validationMessage))
        {
            ErrorMessage = validationMessage;
            return;
        }

        try
        {
            await using var database = new HisabProDbContext(LocalDatabase.CreateOptions());
            var settings = await database.BusinessConfigurations
                .SingleOrDefaultAsync(configuration => configuration.Id == ConfigurationId);
            if (settings is null)
            {
                settings = new BusinessConfiguration { Id = ConfigurationId };
                database.BusinessConfigurations.Add(settings);
            }

            settings.BusinessName = BusinessName.Trim();
            settings.TradeName = EmptyToNull(TradeName);
            settings.OwnerName = EmptyToNull(OwnerName);
            settings.Gstin = EmptyToNull(Gstin)?.ToUpperInvariant();
            settings.PhoneNumber = EmptyToNull(PhoneNumber);
            settings.AlternatePhoneNumber = EmptyToNull(AlternatePhoneNumber);
            settings.EmailAddress = EmptyToNull(EmailAddress)?.ToLowerInvariant();
            settings.AddressLine1 = EmptyToNull(AddressLine1);
            settings.AddressLine2 = EmptyToNull(AddressLine2);
            settings.City = EmptyToNull(City);
            settings.State = EmptyToNull(State);
            settings.StateCode = EmptyToNull(StateCode);
            settings.PostalCode = EmptyToNull(PostalCode);
            settings.FinancialYearStartMonth = FinancialYearStartMonth;
            settings.SalesInvoicePrefix = SalesInvoicePrefix.Trim();
            settings.PurchaseNumberPrefix = PurchaseNumberPrefix.Trim();
            settings.UpdatedAtUtc = DateTime.UtcNow;

            await database.SaveChangesAsync();
            StatusMessage = "Business settings saved. New sales and purchase documents will use these defaults.";
        }
        catch (DbUpdateException exception)
        {
            ErrorMessage = $"Could not save business settings: {exception.GetBaseException().Message}";
        }
        catch (SqliteException exception)
        {
            ErrorMessage = $"Could not save business settings to storage: {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = $"Could not save business settings: {exception.Message}";
        }
    }

    private bool Validate(out string message)
    {
        if (string.IsNullOrWhiteSpace(BusinessName) || BusinessName.Trim().Length > 200)
        {
            message = "Enter the registered business name (up to 200 characters).";
            return false;
        }

        if (new[] { TradeName, OwnerName }.Any(value => value.Trim().Length > 200))
        {
            message = "Trade and owner names must be 200 characters or fewer.";
            return false;
        }

        if (Gstin.Trim().Length > 15 ||
            (Gstin.Trim().Length > 0 &&
             (Gstin.Trim().Length != 15 || !Gstin.Trim().All(char.IsLetterOrDigit))))
        {
            message = "Enter a 15-character GSTIN or leave the field blank.";
            return false;
        }

        if (new[] { PhoneNumber, AlternatePhoneNumber }.Any(value => value.Trim().Length > 30))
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
            PostalCode.Trim().Length > 12)
        {
            message = "One or more address fields exceed the allowed length.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(StateCode) &&
            (StateCode.Trim().Length != 2 || !StateCode.Trim().All(char.IsDigit)))
        {
            message = "State code must contain two digits.";
            return false;
        }

        if (FinancialYearStartMonth is < 1 or > 12)
        {
            message = "Choose a valid financial-year start month.";
            return false;
        }

        if (!IsValidPrefix(SalesInvoicePrefix) || !IsValidPrefix(PurchaseNumberPrefix))
        {
            message = "Invoice prefixes must be 1–12 letters, numbers, or hyphens.";
            return false;
        }

        message = string.Empty;
        return true;
    }

    private void ResetForm()
    {
        BusinessName = string.Empty;
        TradeName = string.Empty;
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
        FinancialYearStartMonth = 4;
        SalesInvoicePrefix = "HP";
        PurchaseNumberPrefix = "PUR";
    }

    private static bool IsValidPrefix(string value) =>
        value.Trim().Length is > 0 and <= 12 &&
        value.Trim().All(character => char.IsLetterOrDigit(character) || character == '-');

    private static string? EmptyToNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
