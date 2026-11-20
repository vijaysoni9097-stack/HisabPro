using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Persistence;
using System.IO.Compression;

namespace HisabPro.Desktop.ViewModels;
public partial class BackupImportViewModel
{
    private Func<string, Task<bool>>? savePortableFile;
    public bool UsesPortableFiles => savePortableFile is not null;
    public bool UsesFolders => !UsesPortableFiles;
    public void ConfigurePortableStorage(Func<string, Task<bool>> saveFile)
    {
        savePortableFile = saveFile;
        if (string.IsNullOrWhiteSpace(BackupDirectory))
            BackupDirectory = Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "Backups");
        Directory.CreateDirectory(BackupDirectory);
        CsvDirectory = Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "CsvImports");
        Directory.CreateDirectory(CsvDirectory);
        OnPropertyChanged(nameof(UsesPortableFiles));
        OnPropertyChanged(nameof(UsesFolders));
    }
    [RelayCommand]
    private async Task ExportPortableBackupAsync()
    {
        if (savePortableFile is null || IsBusy) return;
        IsBusy = true; ErrorMessage = "";
        await backupGate.WaitAsync();
        try
        {
            var backup = await BackupAndCsvMigration.CreateBackupAsync(BackupDirectory, RetentionCount);
            StatusMessage = await savePortableFile(backup) ? "Backup saved to your selected location." : "Export cancelled. The backup is still saved inside HisabPro.";
        }
        catch (Exception exception) when (IsExpectedStorageError(exception)) { ErrorMessage = exception.Message; }
        finally { backupGate.Release(); IsBusy = false; }
    }
    [RelayCommand]
    private async Task ExportPortableTemplatesAsync()
    {
        if (savePortableFile is null || IsBusy) return;
        IsBusy = true; ErrorMessage = "";
        var directory = Path.Combine(Path.GetTempPath(), "HisabPro-templates-" + Guid.NewGuid());
        try
        {
            BackupAndCsvMigration.WriteCsvTemplates(directory, SelectedCsvModule.Module);
            var zip = directory + ".zip";
            try
            {
                ZipFile.CreateFromDirectory(directory, zip);
                StatusMessage = await savePortableFile(zip) ? "CSV templates saved. Fill the files, then choose them with Select CSV files." : "Export cancelled.";
            }
            finally { File.Delete(zip); }
        }
        catch (Exception exception) when (IsExpectedStorageError(exception)) { ErrorMessage = exception.Message; }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); IsBusy = false; }
    }
}
