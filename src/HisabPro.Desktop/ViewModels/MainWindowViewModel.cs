using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using Avalonia.Threading;

namespace HisabPro.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public string LegalNotice { get; } =
        "Licensed software. Use requires a valid license. Unauthorized use, copying, or distribution, or unlawful handling of personal data, may result in legal action under applicable law. (c) EngineerSquare.";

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
    private bool isFirstRun = !LocalOwnerCredentialStore.Exists;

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
    private string username = string.Empty;

    [ObservableProperty]
    private string password = string.Empty;

    [ObservableProperty]
    private string loginError = string.Empty;

    [ObservableProperty]
    private string newUsername = string.Empty;

    [ObservableProperty]
    private string newPassword = string.Empty;

    [ObservableProperty]
    private string confirmPassword = string.Empty;

    public bool IsLoginErrorEmpty => string.IsNullOrEmpty(LoginError);
    public string SystemSettingsExpandGlyph => IsSystemSettingsExpanded ? "⌃" : "⌄";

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

    public MainWindowViewModel()
    {
        DeviceSyncService.Current.StateChanged += () => Dispatcher.UIThread.Post(License.RefreshLicenseStatus);
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(IsAuthenticated))
                HisabPro.Infrastructure.Sync.DeviceSyncService.Current.OwnerSignedIn = IsAuthenticated;
        };
        Overview = new OverviewViewModel(section => NavigateAsync(section));
        License.CompleteOwnerRecoveryCommand.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(License.CompleteOwnerRecoveryCommand.IsRunning))
                LogoutCommand.NotifyCanExecuteChanged();
        };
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
        Username = string.Empty;
        Password = string.Empty;
        NewUsername = string.Empty;
        NewPassword = string.Empty;
        ConfirmPassword = string.Empty;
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

        if (IsFirstRun)
        {
            if (license.IsExpired)
            {
                LoginError = "This license has expired. Import a renewed license before creating the owner account.";
                return;
            }
            await CreateOwnerAccountAsync();
            return;
        }
        else if (await Task.Run(() => LocalOwnerCredentialStore.Verify(Username, Password)))
        {
            LoginError = string.Empty;
            SignedInUsername = Username;
            Password = string.Empty;
            LicenseRuntime.SetLicense(true, license.Payload!.ExpiresAtUtc);
            IsAuthenticated = true;
            await BackupImport.StartAutomaticBackupsAsync();
            await Overview.LoadAsync();
        }
        else
        {
            LoginError = "Incorrect username or password.";
            Password = string.Empty;
        }
    }

    private async Task CreateOwnerAccountAsync()
    {
        if (!LicenseRuntime.CanWrite)
        {
            LoginError = LicenseRuntime.ReadOnlyMessage;
            return;
        }

        if (!ValidateNewCredentials(NewUsername, NewPassword, ConfirmPassword, out var error))
        {
            LoginError = error;
            return;
        }

        await Task.Run(() => LocalOwnerCredentialStore.Save(NewUsername.Trim(), NewPassword));
        IsFirstRun = false;
        SignedInUsername = NewUsername.Trim();
        IsAuthenticated = true;
        LicenseRuntime.SetLicense(true, DeviceSyncService.Current.GetLicenseValidation().Payload!.ExpiresAtUtc);
        LoginError = string.Empty;
        NewPassword = string.Empty;
        ConfirmPassword = string.Empty;
        await BackupImport.StartAutomaticBackupsAsync();
        await Overview.LoadAsync();
        await NavigateAsync(LocalDatabase.IsPairedClient ? "Overview" : "Backup settings");
    }

    private static bool ValidateNewCredentials(string username, string password, string confirmation,
        out string error)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Trim().Length < 3)
        {
            error = "Choose a username with at least 3 characters.";
            return false;
        }
        if (string.Equals(username.Trim(), "admin", StringComparison.OrdinalIgnoreCase))
        {
            error = "The username 'admin' is reserved.";
            return false;
        }
        if (password.Length < 8)
        {
            error = "Choose a password with at least 8 characters.";
            return false;
        }
        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            error = "The passwords do not match.";
            return false;
        }
        error = string.Empty;
        return true;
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
}
