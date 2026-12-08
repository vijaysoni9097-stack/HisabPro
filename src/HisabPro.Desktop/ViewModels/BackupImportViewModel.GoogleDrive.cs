using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.CloudBackup;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Desktop.ViewModels;

public partial class BackupImportViewModel
{
    [ObservableProperty] private string driveStatus = "Connect your own Google Drive for daily off-device backups.";
    [ObservableProperty] private bool needsDriveReminder;
    public bool SupportsGoogleDrive => IsBackupSettings && !LocalDatabase.IsPairedClient && (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows());
    private void UpdateDriveStatus()
    {
        var state = GoogleDriveBackup.Current.Status();
        DriveStatus = state.Message + (state.LastSuccessUtc is { } last ? $" Last verified backup: {last.ToLocalTime():g}." : "");
        NeedsDriveReminder = state.NeedsReminder;
    }
    private async Task DriveActionAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true; ErrorMessage = "";
        try { await action(); }
        catch (Exception e) when (e is InvalidOperationException or IOException or OperationCanceledException or System.Net.Http.HttpRequestException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
        { ErrorMessage = e is OperationCanceledException ? "Google Drive connection timed out. Try again." : e.Message; }
        finally { IsBusy = false; UpdateDriveStatus(); }
    }
    [RelayCommand] private Task ConnectDriveAsync() => DriveActionAsync(async () => { await GoogleDriveBackup.Current.ConnectAsync(); await GoogleDriveBackup.Current.RunAsync(true); });
    [RelayCommand] private Task BackupToDriveAsync() => DriveActionAsync(() => GoogleDriveBackup.Current.RunAsync(true));
    [RelayCommand] private Task DisconnectDriveAsync() => DriveActionAsync(() => GoogleDriveBackup.Current.DisconnectAsync());
    private async Task RunDriveScheduleAsync()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows()) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try { UpdateDriveStatus(); await GoogleDriveBackup.Current.RunAsync(); UpdateDriveStatus(); }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
            { DriveStatus = "Open Backup settings to reconnect Google Drive. " + e.Message; }
        } while (await timer.WaitForNextTickAsync());
    }
}
