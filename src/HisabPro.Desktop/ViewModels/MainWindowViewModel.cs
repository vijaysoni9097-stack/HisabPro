using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using Avalonia.Threading;
using HisabPro.Core.Business;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public string ApplicationVersion { get; } = GetApplicationVersion();

    public string LegalNotice { get; } =
        "Licensed software. Use requires a valid license. Unauthorized use, copying, or distribution, or unlawful handling of personal data, may result in legal action under applicable law. (c) EngineerSquare.";

    private static string GetApplicationVersion()
    {
        // This view model is compiled into the shared UI assembly, whose own package
        // version is 1.0.0. Read the executable's version so desktop builds match
        // the version used by the installer and release manifest.
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version
                      ?? typeof(MainWindowViewModel).Assembly.GetName().Version;
        return version is null ? "Version unavailable" : $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
    }

    private static readonly IReadOnlyDictionary<string, string> SectionDescriptions =
        new Dictionary<string, string>
        {
            ["Overview"] = "Your sales, purchases, expenses, and stock at a glance.",
            ["Products & stock"] = "Manage products, category-specific attributes, units, and stock movements.",
            ["Gallery"] = "Explore your product collection and present it to customers.",
            ["Sales & billing"] = "Create sales invoices, record payments, and manage GST billing.",
            ["Customers"] = "Search customer contacts and review their sales history.",
            ["Expenses"] = "Record freight, salaries, gifts, and other business payments.",
            ["Purchases"] = "Record supplier purchases, purchase returns, and related payments.",
            ["Suppliers"] = "Maintain supplier contact and tax details.",
            ["Accounts & reports"] = "Review business accounts, tax summaries, and management reports.",
            ["Business settings"] = "Configure your business profile and invoice preferences.",
            ["Backup settings"] = "Choose where automatic and manual business data backups are stored.",
            ["Restore & import"] = "Restore a database backup or import CSV data by module.",
            ["License & recovery"] = "View license status, import renewal files, or reset the owner sign-in.",
            ["Sync devices"] = "Connect your desktop and phone to the same business.",
            ["WhatsApp settings"] = "Configure automatic invoice and customer-payment WhatsApp notifications."
        };

    [ObservableProperty]
    private string pageTitle = "Overview";

    [ObservableProperty]
    private string pageDescription = SectionDescriptions["Overview"];

    [ObservableProperty]
    private bool isDashboard = true;

    [ObservableProperty]
    private bool isSales;

    [ObservableProperty]
    private bool isCustomers;

    [ObservableProperty]
    private bool isProducts;

    [ObservableProperty]
    private bool isGallery;

    [ObservableProperty]
    private bool isPurchases;

    [ObservableProperty]
    private bool isExpenses;

    [ObservableProperty]
    private bool isSuppliers;

    [ObservableProperty]
    private bool isAccountsReports;

    [ObservableProperty]
    private bool isBusinessSettings;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LogoutCommand))]
    private bool isAuthenticated;

    [ObservableProperty]
    private string signedInUsername = string.Empty;

    [ObservableProperty]
    private bool isBackupSettings;

    [ObservableProperty]
    private bool isRestoreImport;

    [ObservableProperty]
    private bool isLicenseAndRecovery;

    [ObservableProperty]
    private bool isWhatsAppSettings;

    [ObservableProperty]
    private bool isSyncDevices;

    [ObservableProperty]
    private bool isSystemSettingsExpanded;

    [ObservableProperty]
    private string username = LocalOwnerCredentialStore.Load()?.Username ?? string.Empty;

    [ObservableProperty]
    private string password = string.Empty;

    [ObservableProperty]
    private string loginError = string.Empty;

    [ObservableProperty]
    private bool needsOwnerSetup = !LocalOwnerCredentialStore.Exists;

    [ObservableProperty]
    private string setupOwnerName = string.Empty;

    [ObservableProperty]
    private string setupBusinessName = string.Empty;

    [ObservableProperty]
    private string setupMobileNumber = string.Empty;

    [ObservableProperty]
    private string setupEmail = string.Empty;

    [ObservableProperty]
    private string setupPassword = string.Empty;

    [ObservableProperty]
    private string setupPasswordConfirmation = string.Empty;

    [ObservableProperty]
    private string setupError = string.Empty;

    public bool IsLoginErrorEmpty => string.IsNullOrEmpty(LoginError);
    public bool IsSetupErrorEmpty => string.IsNullOrEmpty(SetupError);

    public string SystemSettingsExpandGlyph =>
        IsSystemSettingsExpanded ? "⌃" : "⌄";

    public bool ShowOwnerSetup =>
        License.IsLicenseActivated && NeedsOwnerSetup;

    public bool ShowSignIn =>
        License.IsLicenseActivated && !NeedsOwnerSetup;

    partial void OnSetupErrorChanged(string value) =>
        OnPropertyChanged(nameof(IsSetupErrorEmpty));

    partial void OnNeedsOwnerSetupChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowOwnerSetup));
        OnPropertyChanged(nameof(ShowSignIn));
    }

    partial void OnIsSystemSettingsExpandedChanged(bool value) =>
        OnPropertyChanged(nameof(SystemSettingsExpandGlyph));

    [RelayCommand]
    private void ToggleSystemSettings() =>
        IsSystemSettingsExpanded = !IsSystemSettingsExpanded;

    public OverviewViewModel Overview { get; }
    public LowStockTickerViewModel LowStock { get; } = new();
    public SalesViewModel Sales { get; } = new();
    public CustomersViewModel Customers { get; } = new();
    public ProductStockViewModel ProductStock { get; } = new();
    public ProductGalleryViewModel Gallery { get; } = new();
    public PurchasesViewModel Purchases { get; } = new();
    public ExpensesViewModel Expenses { get; } = new();
    public SuppliersViewModel Suppliers { get; } = new();
    public AccountsReportsViewModel AccountsReports { get; } = new();
    public BusinessSettingsViewModel BusinessSettings { get; } = new();
    public BackupImportViewModel BackupImport { get; } = new();
    public LicenseViewModel License { get; } = new();
    public WhatsAppSettingsViewModel WhatsAppSettings { get; } = new();
    public SyncSettingsViewModel SyncDevices { get; } = new();
    public SyncSettingsViewModel ActivationPairing { get; } = new() { ActivateAfterPairing = true };
    public ProductOffersViewModel Offers { get; } = new();

    public MainWindowViewModel()
    {
        if (UniversalLicensing.RegistrationDetails is { } registration)
        {
            SetupOwnerName = registration.CustomerName;
            SetupMobileNumber = registration.Phone;
            SetupEmail = registration.Email;
            SetupBusinessName = registration.BusinessName;
        }

        License.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(ShowOwnerSetup));
            OnPropertyChanged(nameof(ShowSignIn));
        };

        DeviceSyncService.Current.StateChanged += () => Dispatcher.UIThread.Post(License.RefreshLicenseStatus);
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(IsAuthenticated))
            {
                HisabPro.Infrastructure.Sync.DeviceSyncService.Current.OwnerSignedIn = IsAuthenticated;
                if (IsAuthenticated) _ = Offers.LoadAsync();
            }
        };
        _ = RefreshOffersPeriodicallyAsync();
        Overview = new OverviewViewModel(section => NavigateAsync(section));
        License.CompleteOwnerRecoveryCommand.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(License.CompleteOwnerRecoveryCommand.IsRunning))
                LogoutCommand.NotifyCanExecuteChanged();
        };
        License.OwnerCredentialsReset += username =>
        {
            Username = username;
            Password = string.Empty;
            LoginError = string.Empty;
        };
    }

    private async Task RefreshOffersPeriodicallyAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync())
        {
            if (IsAuthenticated) await Offers.LoadAsync();
        }
    }

    partial void OnLoginErrorChanged(string value) => OnPropertyChanged(nameof(IsLoginErrorEmpty));

    private bool CanLogout() => IsAuthenticated && !License.CompleteOwnerRecoveryCommand.IsRunning;

    [RelayCommand(CanExecute = nameof(CanLogout))]
    private void Logout()
    {
        if (!CanLogout()) return;
        Gallery.EndShowcase();
        IsAuthenticated = false;
        SignedInUsername = string.Empty;
        Password = string.Empty;
        LoginError = string.Empty;
        IsSystemSettingsExpanded = false;
        License.ClearRecoveryForm();
        // Keep unfinished business forms in memory for the owner to resume after sign-in.
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        var license = DeviceSyncService.Current.GetLicenseValidation();
        if (!license.IsSignatureValid || license.Payload?.Kind != "license")
        {
            LoginError = "Connect to your licensed desktop or activate this installation before signing in.";
            return;
        }

        if (await Task.Run(() => LocalOwnerCredentialStore.Verify(Username, Password)))
        {
            LoginError = string.Empty;
            SignedInUsername = Username.Trim();
            Password = string.Empty;
            LicenseRuntime.SetLicense(true, license.Payload!.ExpiresAtUtc);
            IsAuthenticated = true;
            await BackupImport.StartAutomaticBackupsAsync();
            await Overview.LoadAsync();
        }
        else
        {
            LoginError = "Incorrect mobile number/username or password.";
            Password = string.Empty;
        }
    }

    public void ConfigureStoragePickers(Func<Task<string?>> chooseBackupFolder,
        Func<Task<string?>> chooseCsvFolder, Func<Task<string?>> chooseBackupFile)
    {
        BackupImport.ConfigureStoragePickers(chooseBackupFolder, chooseCsvFolder, chooseBackupFile,
            ReloadAfterRestoreAsync);
    }

    public void ConfigureLicensePickers(Func<Task<string?>> chooseLicenseFile,
        Func<Task<string?>> chooseRecoveryFile) =>
        License.ConfigurePickers(chooseLicenseFile, chooseRecoveryFile);

    private async Task ReloadAfterRestoreAsync()
    {
        await Overview.LoadAsync();
        await NavigateAsync("Overview");
    }

    [RelayCommand]
    private async Task NavigateAsync(string? section)
    {
        if (!IsAuthenticated || section is null || !SectionDescriptions.TryGetValue(section, out var description))
        {
            return;
        }

        PageTitle = section;
        if (section != "Gallery") Gallery.EndShowcase();
        PageDescription = description;
        IsSales = section == "Sales & billing";
        IsCustomers = section == "Customers";
        IsProducts = section == "Products & stock";
        IsGallery = section == "Gallery";
        IsPurchases = section == "Purchases";
        IsExpenses = section == "Expenses";
        IsSuppliers = section == "Suppliers";
        IsAccountsReports = section == "Accounts & reports";
        IsBusinessSettings = section == "Business settings";
        IsBackupSettings = section == "Backup settings";
        IsRestoreImport = section == "Restore & import";
        BackupImport.SetViewMode(IsBackupSettings, IsRestoreImport);
        IsLicenseAndRecovery = section == "License & recovery";
        IsWhatsAppSettings = section == "WhatsApp settings";
        IsSyncDevices = section == "Sync devices";
        IsDashboard = !IsSales && !IsCustomers && !IsProducts && !IsGallery && !IsPurchases && !IsExpenses && !IsSuppliers &&
                      !IsAccountsReports && !IsBusinessSettings && !IsBackupSettings && !IsRestoreImport &&
                      !IsLicenseAndRecovery && !IsWhatsAppSettings && !IsSyncDevices;
        if (IsSales)
        {
            await Sales.LoadAsync();
        }
        else if (IsCustomers)
        {
            await Customers.LoadAsync();
        }
        else if (IsProducts)
        {
            await ProductStock.LoadAsync();
        }
        else if (IsGallery)
        {
            await Gallery.LoadAsync();
        }
        else if (IsPurchases)
        {
            await Purchases.LoadAsync();
        }
        else if (IsExpenses)
        {
            await Expenses.LoadAsync();
        }
        else if (IsSuppliers)
        {
            await Suppliers.LoadAsync();
        }
        else if (IsAccountsReports)
        {
            await AccountsReports.LoadAsync();
        }
        else if (IsBusinessSettings)
        {
            await BusinessSettings.LoadAsync();
        }
        else if (IsBackupSettings || IsRestoreImport)
        {
            BackupImport.ReloadSettings();
        }
        else if (IsLicenseAndRecovery)
        {
            License.RefreshLicenseStatus();
        }
        else if (IsWhatsAppSettings)
        {
            WhatsAppSettings.Load();
        }
        else if (section == "Overview")
        {
            await Overview.LoadAsync();
        }
    }

    [RelayCommand]
private async Task CreateOwnerAccountAsync()
{
    SetupError = string.Empty;

    var mobile = SetupMobileNumber.Trim();

    if (string.IsNullOrWhiteSpace(SetupOwnerName))
    {
        SetupError = "Enter the owner's full name.";
        return;
    }

    if (string.IsNullOrWhiteSpace(SetupBusinessName))
    {
        SetupError = "Enter the business name.";
        return;
    }

    if (!LocalOwnerCredentialStore.IsMobileUsername(mobile))
    {
        SetupError = "Enter a valid 10-digit mobile number.";
        return;
    }

    if (SetupPassword.Length < 8)
    {
        SetupError = "Password must contain at least 8 characters.";
        return;
    }

    if (SetupPassword != SetupPasswordConfirmation)
    {
        SetupError = "The passwords do not match.";
        return;
    }

    if (LocalOwnerCredentialStore.Exists)
    {
        NeedsOwnerSetup = false;
        SetupError =
            "An owner account already exists on this device. Please sign in instead.";
        return;
    }

    var license = DeviceSyncService.Current.GetLicenseValidation();

    if (!license.IsSignatureValid ||
        license.Payload?.Kind != "license")
    {
        SetupError = "Activate this installation before creating an owner account.";
        return;
    }

    try
    {
        LicenseRuntime.SetLicense(
            true,
            license.Payload.ExpiresAtUtc);

        await using var database =
            new HisabProDbContext(LocalDatabase.CreateOptions());

        var existingBusiness = await database.BusinessConfigurations
            .SingleOrDefaultAsync(configuration => configuration.Id == 1);

        if (existingBusiness is not null &&
            !string.IsNullOrWhiteSpace(existingBusiness.BusinessName))
        {
            SetupError =
                "A business profile already exists. Please review it before creating an account.";
            return;
        }

        var business = existingBusiness ?? new BusinessConfiguration
        {
            Id = 1
        };

        business.BusinessName = SetupBusinessName.Trim();
        business.OwnerName = SetupOwnerName.Trim();
        business.PhoneNumber = mobile;
        business.EmailAddress = string.IsNullOrWhiteSpace(SetupEmail)
            ? null
            : SetupEmail.Trim().ToLowerInvariant();
        business.UpdatedAtUtc = DateTime.UtcNow;

        if (existingBusiness is null)
            database.BusinessConfigurations.Add(business);

        await database.SaveChangesAsync();

        // Never overwrite credentials if an account appeared during setup.
        if (LocalOwnerCredentialStore.Exists)
        {
            SetupError =
                "An owner account already exists. Please sign in.";
            return;
        }

        LocalOwnerCredentialStore.Save(mobile, SetupPassword);

        Username = mobile;
        SignedInUsername = mobile;
        Password = string.Empty;
        SetupPassword = string.Empty;
        SetupPasswordConfirmation = string.Empty;
        LoginError = string.Empty;

        NeedsOwnerSetup = false;
        IsAuthenticated = true;

        await BackupImport.StartAutomaticBackupsAsync();
        await Overview.LoadAsync();
    }
    catch (Exception exception) when (
        exception is InvalidOperationException
            or IOException
            or UnauthorizedAccessException
            or DbUpdateException
            or Microsoft.Data.Sqlite.SqliteException)
    {
        SetupError = $"Could not complete setup: {exception.Message}";
    }
}
}
