using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Runtime.InteropServices;

namespace HisabPro.Desktop.ViewModels;

public sealed record CsvModuleOption(string Name, CsvImportModule Module, string Description);

public partial class BackupImportViewModel : ObservableObject
{
    public IReadOnlyList<CsvModuleOption> CsvModules { get; } =
    [
        new("Products & stock", CsvImportModule.ProductsAndStock,
            "Categories, products, and opening stock as of the migration date."),
        new("Customers & suppliers", CsvImportModule.CustomersAndSuppliers,
            "Customer and supplier contact and tax details."),
        new("Sales & billing", CsvImportModule.SalesAndBilling,
            "Sales invoices and invoice lines. Import Products & stock first."),
        new("Purchases", CsvImportModule.Purchases,
            "Purchase invoices and invoice lines. Import Products & stock first.")
    ];

    private Func<Task<string?>> chooseBackupFolder = () => Task.FromResult<string?>(null);
    private Func<Task<string?>> chooseCsvFolder = () => Task.FromResult<string?>(null);
    private Func<Task<string?>> chooseBackupFile = () => Task.FromResult<string?>(null);
    private Func<Task>? afterRestore;
    private readonly SemaphoreSlim backupGate = new(1, 1);
    private bool automaticBackupLoopStarted;

    [ObservableProperty]
    private string backupDirectory = string.Empty;

    [ObservableProperty]
    private string csvDirectory = string.Empty;

    [ObservableProperty]
    private int backupIntervalDays = 1;

    [ObservableProperty]
    private int retentionCount = 30;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool hasCompletedInitialImport;

    [ObservableProperty]
    private bool isBackupSettings = true;

    [ObservableProperty]
    private bool isRestoreImport;

    [ObservableProperty]
    private string? lastBackupPath;

    [ObservableProperty]
    private CsvModuleOption selectedCsvModule = new(
        "Products & stock", CsvImportModule.ProductsAndStock,
        "Categories, products, and opening stock as of the migration date.");

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);
    public BackupImportViewModel() => ReloadSettings();

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public void ConfigureStoragePickers(Func<Task<string?>> pickBackupFolder,
        Func<Task<string?>> pickCsvFolder, Func<Task<string?>> pickBackupFile,
        Func<Task>? onRestore = null)
    {
        chooseBackupFolder = pickBackupFolder;
        chooseCsvFolder = pickCsvFolder;
        chooseBackupFile = pickBackupFile;
        afterRestore = onRestore;
    }

    public void ReloadSettings()
    {
        var settings = DesktopSettingsStore.Load();
        BackupDirectory = settings.BackupDirectory;
        BackupIntervalDays = settings.BackupIntervalDays;
        RetentionCount = settings.BackupRetentionCount;
        HasCompletedInitialImport = settings.HasCompletedInitialImport;
        ErrorMessage = string.Empty;
    }

    public void SetViewMode(bool showBackupSettings, bool showRestoreImport)
    {
        IsBackupSettings = showBackupSettings;
        IsRestoreImport = showRestoreImport;
        OnPropertyChanged(nameof(SupportsGoogleDrive));
    }

    [RelayCommand]
    private async Task ChooseBackupFolderAsync()
    {
        var path = await chooseBackupFolder();
        if (path is not null)
        {
            BackupDirectory = path;
        }
    }

    [RelayCommand]
    private async Task ChooseCsvFolderAsync()
    {
        var path = await chooseCsvFolder();
        if (path is not null)
        {
            CsvDirectory = path;
        }
    }

    [RelayCommand]
    private async Task ChooseBackupFileAsync()
    {
        var path = await chooseBackupFile();
        if (path is not null)
        {
            LastBackupPath = path;
        }
    }

    [RelayCommand]
    private void SaveBackupSettings()
    {
        if (!ValidateBackupSettings())
        {
            return;
        }

        var settings = DesktopSettingsStore.Load();
        if (!string.Equals(settings.BackupDirectory, BackupDirectory, StringComparison.Ordinal))
        {
            settings.LastAutomaticBackupUtc = null;
        }
        settings.BackupDirectory = BackupDirectory;
        settings.BackupIntervalDays = BackupIntervalDays;
        settings.BackupRetentionCount = RetentionCount;
        DesktopSettingsStore.Save(settings);
        ErrorMessage = string.Empty;
        StatusMessage = "Backup location and schedule saved for this computer.";
    }

    [RelayCommand]
    private async Task BackupNowAsync()
    {
        IsBusy = true;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            if (!ValidateBackupSettings())
            {
                return;
            }
            await backupGate.WaitAsync();
            try
            {
                var settings = DesktopSettingsStore.Load();
                settings.BackupDirectory = BackupDirectory;
                settings.BackupIntervalDays = BackupIntervalDays;
                settings.BackupRetentionCount = RetentionCount;
                DesktopSettingsStore.Save(settings);
                LastBackupPath = await BackupAndCsvMigration.CreateBackupAsync(
                    BackupDirectory, RetentionCount);
                settings.LastAutomaticBackupUtc = DateTime.UtcNow;
                DesktopSettingsStore.Save(settings);
                StatusMessage = $"Backup created: {LastBackupPath}";
            }
            finally
            {
                backupGate.Release();
            }
        }
        catch (Exception exception) when (IsExpectedStorageError(exception))
        {
            ErrorMessage = $"Backup failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            StatusMessage = string.Empty;
            return;
        }

        if (string.IsNullOrWhiteSpace(LastBackupPath))
        {
            await ChooseBackupFileAsync();
        }
        if (string.IsNullOrWhiteSpace(LastBackupPath))
        {
            return;
        }
        if (!ValidateBackupSettings())
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            await backupGate.WaitAsync();
            try
            {
                var safetyCopy = await BackupAndCsvMigration.RestoreBackupAsync(
                    LastBackupPath, BackupDirectory, RetentionCount);
                StatusMessage = $"Backup restored. A safety copy was saved at: {safetyCopy}";
                if (afterRestore is not null)
                {
                    await afterRestore();
                }
            }
            finally
            {
                backupGate.Release();
            }
        }
        catch (Exception exception) when (IsExpectedStorageError(exception))
        {
            ErrorMessage = $"Restore failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ExportCsvTemplates()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(CsvDirectory))
            {
                ErrorMessage = "Choose a folder for the CSV templates first.";
                return;
            }

            BackupAndCsvMigration.WriteCsvTemplates(CsvDirectory, SelectedCsvModule.Module);
            ErrorMessage = string.Empty;
            StatusMessage = $"{SelectedCsvModule.Name} CSV templates written to: {CsvDirectory}";
        }
        catch (Exception exception) when (IsExpectedStorageError(exception))
        {
            ErrorMessage = $"Could not write CSV templates: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task ImportCsvAsync()
    {
        if (!LicenseRuntime.CanWrite)
        {
            ErrorMessage = LicenseRuntime.ReadOnlyMessage;
            StatusMessage = string.Empty;
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            var result = await BackupAndCsvMigration.ImportCsvModuleAsync(
                CsvDirectory, SelectedCsvModule.Module);
            var settings = DesktopSettingsStore.Load();
            settings.HasCompletedInitialImport = true;
            DesktopSettingsStore.Save(settings);
            HasCompletedInitialImport = true;
            StatusMessage = SelectedCsvModule.Module switch
            {
                CsvImportModule.ProductsAndStock =>
                    $"Products & stock imported: {result.Categories} categories, {result.Products} products, {result.OpeningBalances} opening balances.",
                CsvImportModule.CustomersAndSuppliers =>
                    $"Customers & suppliers imported: {result.Customers} customers and {result.Suppliers} suppliers.",
                CsvImportModule.SalesAndBilling =>
                    $"Sales & billing imported: {result.SalesInvoices} invoices.",
                CsvImportModule.Purchases =>
                    $"Purchases imported: {result.PurchaseInvoices} invoices.",
                _ => throw new ArgumentOutOfRangeException(nameof(SelectedCsvModule), SelectedCsvModule,
                    "Unknown CSV import module.")
            };
        }
        catch (Exception exception) when (IsExpectedStorageError(exception))
        {
            ErrorMessage = $"CSV migration failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task StartAutomaticBackupsAsync()
    {
        if (LocalDatabase.IsPairedClient) return;
        if (automaticBackupLoopStarted)
        {
            return;
        }

        automaticBackupLoopStarted = true;
        _ = RunDriveScheduleAsync();
        await RunScheduledBackupIfDueAsync();
        _ = RunBackupScheduleAsync();
    }

    private async Task RunBackupScheduleAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync())
        {
            await RunScheduledBackupIfDueAsync();
        }
    }

    private async Task RunScheduledBackupIfDueAsync()
    {
        await backupGate.WaitAsync();
        try
        {
            var settings = DesktopSettingsStore.Load();
            if (string.IsNullOrWhiteSpace(settings.BackupDirectory) ||
                !Directory.Exists(settings.BackupDirectory) ||
                settings.BackupIntervalDays is < 1 or > 365)
            {
                return;
            }

            var due = settings.LastAutomaticBackupUtc is null ||
                      DateTime.UtcNow - settings.LastAutomaticBackupUtc.Value >=
                      TimeSpan.FromDays(settings.BackupIntervalDays);
            if (!due)
            {
                return;
            }

            await BackupAndCsvMigration.CreateBackupAsync(
                settings.BackupDirectory, settings.BackupRetentionCount);
            settings.LastAutomaticBackupUtc = DateTime.UtcNow;
            DesktopSettingsStore.Save(settings);
            StatusMessage = $"Scheduled backup completed at {DateTime.Now:g}.";
            ErrorMessage = string.Empty;
        }
        catch (Exception exception) when (IsExpectedStorageError(exception))
        {
            ErrorMessage = $"Scheduled backup failed: {exception.Message}";
        }
        finally
        {
            backupGate.Release();
        }
    }

    private static bool IsExpectedStorageError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SqliteException or
            InvalidOperationException or InvalidDataException or ArgumentException or
            DbUpdateException;

    private bool ValidateBackupSettings()
    {
        if (LocalDatabase.IsPairedClient)
        {
            ErrorMessage = "Manage shared business backups on the host device.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(BackupDirectory))
        {
            ErrorMessage = "Choose a separate backup folder before saving the backup plan.";
            StatusMessage = string.Empty;
            return false;
        }
        if (!Directory.Exists(BackupDirectory))
        {
            ErrorMessage = "The selected backup folder no longer exists. Choose an available folder.";
            StatusMessage = string.Empty;
            return false;
        }
        var databaseDirectory = Path.GetDirectoryName(LocalDatabase.GetDatabasePath());
        var pathComparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (Path.GetFullPath(BackupDirectory).Equals(Path.GetFullPath(databaseDirectory!),
                pathComparison))
        {
            ErrorMessage = "Choose a folder other than HisabPro's working database folder.";
            StatusMessage = string.Empty;
            return false;
        }
        if (BackupIntervalDays is < 1 or > 365 || RetentionCount is < 1 or > 365)
        {
            ErrorMessage = "Backup frequency and retention must each be between 1 and 365.";
            StatusMessage = string.Empty;
            return false;
        }

        return true;
    }
}
