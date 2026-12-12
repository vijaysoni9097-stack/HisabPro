using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HisabPro.Infrastructure.Messaging;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Desktop.ViewModels;

public partial class WhatsAppSettingsViewModel : ObservableObject
{
    [ObservableProperty]
    private string phoneNumberId = string.Empty;

    [ObservableProperty]
    private string accessToken = string.Empty;

    [ObservableProperty]
    private string templateName = "hisabpro_invoice_notification";

    [ObservableProperty]
    private string languageCode = "en";

    [ObservableProperty]
    private string graphApiVersion = "v23.0";

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);
    public string ConfigurationStatus =>
        !string.IsNullOrWhiteSpace(PhoneNumberId) &&
        !string.IsNullOrWhiteSpace(AccessToken) &&
        !string.IsNullOrWhiteSpace(TemplateName)
            ? "WhatsApp Cloud API settings are configured."
            : "WhatsApp notifications are not configured.";

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnPhoneNumberIdChanged(string value) => OnPropertyChanged(nameof(ConfigurationStatus));
    partial void OnAccessTokenChanged(string value) => OnPropertyChanged(nameof(ConfigurationStatus));
    partial void OnTemplateNameChanged(string value) => OnPropertyChanged(nameof(ConfigurationStatus));

    public void Load()
    {
        var settings = DesktopSettingsStore.Load().WhatsApp;
        PhoneNumberId = settings.PhoneNumberId;
        AccessToken = settings.AccessToken;
        TemplateName = string.IsNullOrWhiteSpace(settings.TemplateName)
            ? "hisabpro_invoice_notification"
            : settings.TemplateName;
        LanguageCode = settings.LanguageCode;
        GraphApiVersion = settings.GraphApiVersion;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
    }

    [RelayCommand]
    private void Save()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        var settings = new WhatsAppIntegrationSettings
        {
            PhoneNumberId = PhoneNumberId.Trim(),
            AccessToken = AccessToken.Trim(),
            TemplateName = TemplateName.Trim(),
            LanguageCode = LanguageCode.Trim(),
            GraphApiVersion = GraphApiVersion.Trim()
        };

        try
        {
            WhatsAppCloudApiClient.ValidateSettings(settings);
            var desktopSettings = DesktopSettingsStore.Load();
            desktopSettings.WhatsApp = settings;
            DesktopSettingsStore.Save(desktopSettings);
            StatusMessage = "WhatsApp Cloud API settings saved on this computer.";
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Could not save WhatsApp settings: {exception.Message}";
        }
    }

    [RelayCommand]
    private void Disable()
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        try
        {
            var desktopSettings = DesktopSettingsStore.Load();
            desktopSettings.WhatsApp = new WhatsAppIntegrationSettings();
            DesktopSettingsStore.Save(desktopSettings);
            PhoneNumberId = string.Empty;
            AccessToken = string.Empty;
            TemplateName = string.Empty;
            LanguageCode = "en";
            GraphApiVersion = "v23.0";
            StatusMessage = "WhatsApp notifications are disabled and the saved token was removed from local settings.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Could not disable WhatsApp notifications: {exception.Message}";
        }
    }
}
