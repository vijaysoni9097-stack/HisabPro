using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
namespace HisabPro.Infrastructure.Licensing;

public sealed record InstallationRegistrationDetails(
    string CustomerName,
    string Email,
    string Phone,
    string BusinessName);

public sealed record InstallationCredential(
    string Token,
    DateTime InstalledAt,
    bool Registered = false,
    string? Reference = null,
    string? CustomerName = null,
    string? Email = null,
    string? Phone = null,
    string? BusinessName = null);
public sealed record InstallationStatus(string? Id, string? Status, string? LicenseJson, string? RevocationJson, string? Message);
public static class UniversalLicensing
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim Gate = new(1,1);
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    private static string CredentialPath => Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "installation-credential.protected");
    private static string RevocationPath => Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "license-revocation.json");
    private static volatile bool revoked;
    public static bool IsRevoked => revoked;
    public static bool IsRegistered => ReadCredential()?.Registered == true;
    public static string? Reference => ReadCredential()?.Reference;
    public static InstallationRegistrationDetails? RegistrationDetails
    {
        get
        {
            var credential = ReadCredential();
            return credential?.Registered == true
                ? new InstallationRegistrationDetails(
                    credential.CustomerName ?? string.Empty,
                    credential.Email ?? string.Empty,
                    credential.Phone ?? string.Empty,
                    credential.BusinessName ?? string.Empty)
                : null;
        }
    }
    private static InstallationCredential? ReadCredential()
    {
        if (!File.Exists(CredentialPath)) return null;
        var data = File.ReadAllBytes(CredentialPath);
        if (OperatingSystem.IsWindows()) data = DesktopSyncSecretStore.WindowsProtect(data, false);
        return JsonSerializer.Deserialize<InstallationCredential>(data, Json);
    }
    private static void SaveCredential(InstallationCredential value)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (OperatingSystem.IsWindows()) data = DesktopSyncSecretStore.WindowsProtect(data, true);
        var temporary = CredentialPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options=new FileStreamOptions { Mode=FileMode.CreateNew,Access=FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using (var stream = new FileStream(temporary, options)) stream.Write(data);
        File.Move(temporary, CredentialPath, true);
    }
    private static Dictionary<string, object?> Proof(InstallationCredential credential) => new()
    {
        ["productId"]="hisabpro",["installationId"]=LicenseService.InstallationId,
        ["deviceId"]=DesktopDeviceIdentity.GetDeviceId(),["token"]=credential.Token
    };

    public static Dictionary<string, object?> GetWhatsAppServiceProof()
    {
        var credential = ReadCredential();
        if (credential?.Registered != true)
            throw new InvalidOperationException("Register and activate this HisabERP installation before sending invoice notifications.");
        return Proof(credential);
    }
    private static async Task<InstallationStatus> SendAsync(string action, Dictionary<string,object?> body)
    {
        using var response = await Http.PostAsJsonAsync("https://www.engineersquare.in/api/licensing/" + action, body);
        if (response.Content.Headers.ContentLength > 32768) throw new InvalidOperationException("The licensing response is invalid.");
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var buffer = new MemoryStream(); var bytes = new byte[4096]; int count;
        while ((count = await stream.ReadAsync(bytes)) > 0) {
            if (buffer.Length + count > 32768) throw new InvalidOperationException("The licensing response is invalid.");
            buffer.Write(bytes,0,count);
        }
        using var document = JsonDocument.Parse(buffer.ToArray());
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(document.RootElement.TryGetProperty("message",out var message) ? message.GetString() : "Licensing is temporarily unavailable.");
        // Activate has an HTTP status number for backward compatibility; only
        // registration/status use a string state.
        if (action == "activate") return new(null,"activated",document.RootElement.GetProperty("licenseJson").GetString(),null,null);
        return JsonSerializer.Deserialize<InstallationStatus>(buffer.ToArray(),Json) ?? throw new InvalidOperationException("The licensing response is invalid.");
    }
    public static async Task RegisterAsync(string customer, string email, string phone, string business)
    {
        await Gate.WaitAsync();
        try {
            var credential = ReadCredential() ?? new InstallationCredential(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)), DateTime.UtcNow);
            SaveCredential(credential); // Persist before sending, so interrupted registrations can retry safely.
            var body = Proof(credential);
            body["customerName"]=customer.Trim(); body["email"]=email.Trim();body["phone"]=phone.Trim();body["businessName"]=business.Trim();
            body["platform"]=OperatingSystem.IsWindows()?"windows":"macos";body["machineName"]=Environment.MachineName;
            body["osVersion"]=RuntimeInformation.OSDescription;body["architecture"]=RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
            body["appVersion"]=System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3)??"1.0.3";
            body["installedAt"]=credential.InstalledAt;body["consent"]=true;
            var result=await SendAsync("register",body);
            SaveCredential(credential with
            {
                Registered = true,
                Reference = result.Id,
                CustomerName = customer.Trim(),
                Email = email.Trim(),
                Phone = phone.Trim(),
                BusinessName = business.Trim()
            });
        } finally { Gate.Release(); }
    }
    public static async Task ActivateAsync(string code)
    {
        if (!ActivationRequest.IsFiveDigitCode(code)) throw new InvalidOperationException("Enter your five-digit activation code.");
        var credential=ReadCredential()??throw new InvalidOperationException("Register this computer first.");
        var proof=Proof(credential); proof["code"]=code;
        var result=await SendAsync("activate",proof);
        AcceptLicence(result.LicenseJson);
    }
    private static void AcceptLicence(string? json)
    {
        if (json is null) return;
        var validation=LicenseService.ValidateForDevice(json,LicenseService.InstallationId,DesktopDeviceIdentity.GetDeviceId());
        if (!validation.IsSignatureValid) throw new InvalidOperationException(validation.Message);
        if (validation.Payload?.ProductId!="hisabpro" || validation.Payload.DeviceId!=DesktopDeviceIdentity.GetDeviceId() || validation.Payload.Kind!="license")
            throw new InvalidOperationException("The licence does not match this product and computer.");
        if (validation.IsExpired) throw new InvalidOperationException(validation.Message);
        var current=LicenseService.GetCurrentValidation();
        if (current.Payload is not null && current.Payload.IssuedAtUtc>validation.Payload.IssuedAtUtc) return;
        if (!validation.IsExpired) LicenseService.ImportLicenseJson(json);
        var status=LicenseService.GetCurrentValidation();
        LicenseRuntime.SetLicense(status.IsSignatureValid,status.Payload?.ExpiresAtUtc);
    }
    public static void CheckRevocation(LicensePayload? licence)
    {
        if (licence is null || !File.Exists(RevocationPath)) { revoked=false; return; }
        var validation=LicenseService.Validate(File.ReadAllText(RevocationPath),LicenseService.InstallationId,allowRevocation:true);
        var proof=validation.Payload;
        revoked=validation.IsSignatureValid && proof?.Kind=="revocation" && proof.ProductId=="hisabpro" && proof.DeviceId==DesktopDeviceIdentity.GetDeviceId() && proof.IssuedAtUtc>=licence.IssuedAtUtc;
    }
    public static async Task RefreshAsync()
    {
        var credential=ReadCredential();if(credential?.Registered!=true)return;
        var result=await SendAsync("status",Proof(credential));
        if (result.RevocationJson is {} json) {
            var proof=LicenseService.Validate(json,LicenseService.InstallationId,allowRevocation:true);
            if (!proof.IsSignatureValid || proof.Payload?.Kind!="revocation" || proof.Payload.ProductId!="hisabpro" || proof.Payload.DeviceId!=DesktopDeviceIdentity.GetDeviceId())
                throw new InvalidOperationException("The revocation receipt could not be verified.");
            File.WriteAllText(RevocationPath,json);
        }
        AcceptLicence(result.LicenseJson);
        var status=LicenseService.GetCurrentValidation();
        LicenseRuntime.SetLicense(status.IsSignatureValid,status.Payload?.ExpiresAtUtc);
    }
    public static async Task RefreshWhenAvailableAsync()
    {
        try { await RefreshAsync(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or JsonException or CryptographicException or UnauthorizedAccessException) { /* Offline licences retain their signed expiry. */ }
    }
}
