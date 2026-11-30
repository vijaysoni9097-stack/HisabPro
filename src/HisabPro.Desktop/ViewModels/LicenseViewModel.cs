using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;

namespace HisabPro.Desktop.ViewModels;

public partial class LicenseViewModel : ObservableObject
{
    private Func<Task<string?>> chooseLicenseFile = () => Task.FromResult<string?>(null);
    private Func<Task<string?>> chooseRecoveryFile = () => Task.FromResult<string?>(null);

    [ObservableProperty]
    private string installationId = LicenseService.InstallationId;

    [ObservableProperty]
    private string licenseMessage = string.Empty;

    [ObservableProperty]
    private string recoveryMessage = string.Empty;

    [ObservableProperty]
    private bool isLicenseActivated;

    [ObservableProperty]
    private bool isLicenseReadOnly;

    [ObservableProperty]
    private bool isLicenseExpiringSoon;

    [ObservableProperty]
    private string recoveryUsername = string.Empty;

    [ObservableProperty]
    private string recoveryPassword = string.Empty;

    [ObservableProperty]
    private string recoveryPasswordConfirmation = string.Empty;

    [ObservableProperty]
    private bool hasValidRecoveryFile;

    [ObservableProperty] private string renewalCode = string.Empty;
    [RelayCommand]
    private async Task ApplyRenewalCodeAsync()
    {
        try { await UniversalLicensing.ActivateAsync(RenewalCode); RenewalCode=string.Empty; RefreshLicenseStatus(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException)
        { LicenseMessage=e.Message; }
    }
    [RelayCommand]
    private async Task CheckOnlineRenewalAsync()
    {
        try { await UniversalLicensing.RefreshAsync(); RefreshLicenseStatus(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException)
        { LicenseMessage=e.Message; }
    }
    private string? recoveryId;

    public void ClearRecoveryForm()
    {
        RecoveryUsername = string.Empty;
        RecoveryPassword = string.Empty;
        RecoveryPasswordConfirmation = string.Empty;
        RecoveryMessage = string.Empty;
        HasValidRecoveryFile = false;
        recoveryId = null;
    }

    public LicenseViewModel() => RefreshLicenseStatus();
    public bool IsUsingHostLicense => DeviceSyncService.Current.UsesHostLicense;
    public bool CanImportLocalLicense => !IsUsingHostLicense;

    public void ConfigurePickers(Func<Task<string?>> pickLicenseFile,
        Func<Task<string?>> pickRecoveryFile)
    {
        chooseLicenseFile = pickLicenseFile;
        chooseRecoveryFile = pickRecoveryFile;
    }

    public void RefreshLicenseStatus()
    {
        var validation = DeviceSyncService.Current.GetLicenseValidation();
        OnPropertyChanged(nameof(IsUsingHostLicense));
        OnPropertyChanged(nameof(CanImportLocalLicense));
        IsLicenseActivated = validation.IsSignatureValid && validation.Payload?.Kind == "license";
        IsLicenseReadOnly = validation.IsReadOnly;
        IsLicenseExpiringSoon = validation.IsExpiringSoon;
        LicenseRuntime.SetLicense(IsLicenseActivated, validation.Payload?.ExpiresAtUtc);
        LicenseMessage = validation.Message;
    }

    [RelayCommand]
    private async Task ImportLicenseAsync()
    {
        if (IsUsingHostLicense)
        {
            LicenseMessage = "This device uses the desktop license. Import the renewal on the desktop, then reconnect here.";
            return;
        }
        var file = await chooseLicenseFile();
        if (file is null)
        {
            return;
        }

        try
        {
            var validation = LicenseService.ImportLicenseFile(file);
            LicenseMessage = validation.Message;
            if (validation.IsSignatureValid && validation.Payload?.Kind == "license" && !validation.IsExpired)
            {
                RefreshLicenseStatus();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidDataException or ArgumentException)
        {
            LicenseMessage = $"Could not read the license file: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task RefreshHostLicenseAsync()
    {
        try { await DeviceSyncService.Current.ReconnectAsync(); RefreshLicenseStatus(); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or
            System.Net.WebSockets.WebSocketException or OperationCanceledException)
        { LicenseMessage = exception.Message; }
    }

    [RelayCommand]
    private async Task SelectRecoveryFileAsync()
    {
        var file = await chooseRecoveryFile();
        if (file is null)
        {
            return;
        }

        try
        {
            var validation = LicenseService.ImportOwnerRecoveryFile(file);
            HasValidRecoveryFile = validation.IsSignatureValid &&
                                   validation.Payload?.Kind == "owner-reset" &&
                                   !validation.IsExpired;
            recoveryId = HasValidRecoveryFile ? validation.Payload!.LicenseId : null;
            RecoveryMessage = HasValidRecoveryFile
                ? $"Verified support recovery file for {validation.Payload!.CustomerName}. Set a new owner username and password."
                : validation.Message;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidDataException or ArgumentException)
        {
            HasValidRecoveryFile = false;
            recoveryId = null;
            RecoveryMessage = $"Could not read the recovery file: {exception.Message}";
        }
    }

    [RelayCommand]
    private async Task CompleteOwnerRecoveryAsync()
    {
        if (!HasValidRecoveryFile || string.IsNullOrWhiteSpace(recoveryId))
        {
            RecoveryMessage = "Select a valid support recovery file first.";
            return;
        }
        if (!ValidateOwnerCredentials(RecoveryUsername, RecoveryPassword, RecoveryPasswordConfirmation,
                out var error))
        {
            RecoveryMessage = error;
            return;
        }

        try
        {
            await Task.Run(() => LocalOwnerCredentialStore.Save(RecoveryUsername.Trim(), RecoveryPassword));
            LicenseService.CompleteOwnerRecovery(recoveryId);
            RecoveryPassword = string.Empty;
            RecoveryPasswordConfirmation = string.Empty;
            HasValidRecoveryFile = false;
            recoveryId = null;
            RecoveryMessage = $"Owner credentials reset for '{RecoveryUsername.Trim()}'. You can sign in now.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidOperationException or InvalidDataException)
        {
            RecoveryMessage = $"Could not reset owner credentials: {exception.Message}";
        }
    }

    private static bool ValidateOwnerCredentials(string username, string password, string confirmation,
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
}
