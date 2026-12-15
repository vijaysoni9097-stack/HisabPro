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

    public event Action<string>? OwnerCredentialsReset;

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
                ? $"Verified support recovery file for {validation.Payload!.CustomerName}. Set a new owner mobile number and password."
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
        try
        {
            var username = RecoveryUsername.Trim();
            var savedCredentials = LocalOwnerCredentialStore.Load();
            var hasSignedRecovery = HasValidRecoveryFile && !string.IsNullOrWhiteSpace(recoveryId);

            if (!hasSignedRecovery)
            {
                var validation = DeviceSyncService.Current.GetLicenseValidation();
                if (!validation.IsSignatureValid || validation.Payload?.Kind != "license")
                {
                    RecoveryMessage = "Activate this installation before resetting its owner password.";
                    return;
                }
                if (savedCredentials is null)
                {
                    RecoveryMessage = "No saved owner account was found.";
                    return;
                }
                if (!string.Equals(savedCredentials.Username, username, StringComparison.Ordinal))
                {
                    RecoveryMessage = "Enter the username already saved for this account.";
                    return;
                }
            }
            else if (!LocalOwnerCredentialStore.IsMobileUsername(username))
            {
                RecoveryMessage = "Enter a 10-digit mobile number without the country code.";
                return;
            }

            if (RecoveryPassword.Length < 8)
            {
                RecoveryMessage = "Choose a password with at least 8 characters.";
                return;
            }
            if (!string.Equals(RecoveryPassword, RecoveryPasswordConfirmation, StringComparison.Ordinal))
            {
                RecoveryMessage = "The passwords do not match.";
                return;
            }

            await Task.Run(() => LocalOwnerCredentialStore.Save(username, RecoveryPassword));
            if (hasSignedRecovery)
                LicenseService.CompleteOwnerRecovery(recoveryId!);
            OwnerCredentialsReset?.Invoke(username);
            RecoveryPassword = string.Empty;
            RecoveryPasswordConfirmation = string.Empty;
            HasValidRecoveryFile = false;
            recoveryId = null;
            RecoveryMessage = $"Password reset for '{username}'. You can sign in now.";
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
        if (!LocalOwnerCredentialStore.IsMobileUsername(username.Trim()))
        {
            error = "Enter a 10-digit mobile number without the country code.";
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
