using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Infrastructure.Licensing;

public static class LicenseService
{
    private const string PublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAumE2k3Mup+5lYP77gJyI
        H/SpCLOT8F37B1VTmtoIlXr2P86R/cLoh4u76z7qLRBybIwyRJX2r2o0Wtv1TMsK
        tCWKuZFP90mXuwF6+e5ce3ufqhpTFMVzw8eb+KGVXqcAe2KuB02Xp7O+fWnr3qhv
        xMu9bP0PVYslMEhQ5hF6m9cMRz708srp4CqfxqDCkbkm9Ky9gj0/rkaRGT4LCVxs
        nQ8kOjmf++1ths4U3QfILb7V2sTNsOEsEYWGBPE+kPbXLqLoqgYObbfY1X8pGFYc
        IphKXkCetbNxvFRR1/at2/Q2iStjmt70+nH7qBJK4TZDU1c2NDmtBTIl4I63Pa9V
        sym8iQ0bA5weiK45t2Z/oEkUW2+IJbBDJEbbX+xSONIFR9qJv798jQg/pHZKhaZS
        sSBc/iWrvtFl/1RJl5jI5BI7/CG7qsSqaoydv/81ZVY3b/pJQJXzz5uRUm/8OLeB
        iGZdUktYZKuf1SU+SKyjorb6Gjm6IFdw+npSwYP/fkt3AgMBAAE=
        -----END PUBLIC KEY-----
        """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        // Signed bytes must not depend on the OS running the verifier.
        NewLine = "\n"
    };
    private static readonly JsonSerializerOptions LegacyWindowsJsonOptions = new(JsonOptions) { NewLine = "\r\n" };

    private static string LicensePath =>
        Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "license.json");

    public static string InstallationId
    {
        get
        {
            var settings = DesktopSettingsStore.Load();
            if (string.IsNullOrWhiteSpace(settings.InstallationId))
            {
                settings.InstallationId = OperatingSystem.IsWindows()
                    ? WindowsDeviceIdentity.GetDeviceId()[..32]
                    : Guid.NewGuid().ToString("N");
                DesktopSettingsStore.Save(settings);
            }
            return settings.InstallationId;
        }
    }

    public static LicenseValidation GetCurrentValidation()
    {
        if (!File.Exists(LicensePath))
        {
            return new LicenseValidation(false, false, 0,
                "Import a signed license file to activate this installation.", null);
        }

        try
        {
            var result = ValidateLocalLicense(File.ReadAllText(LicensePath));
            UniversalLicensing.CheckRevocation(result.Payload);
            return UniversalLicensing.IsRevoked && result.IsSignatureValid
                ? result with { IsExpired = true, DaysRemaining = 0, Message = "This licence has been revoked. Contact Engineer Square. Your business data is preserved." }
                : result;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            return Invalid($"The local license file could not be read: {exception.Message}");
        }
    }

    public static PairedLicenseProof? GetPairingProof(Guid hostId)
    {
        if (!File.Exists(LicensePath)) return null;
        var json = File.ReadAllText(LicensePath, Encoding.UTF8);
        var installationId = InstallationId;
        var validation = ValidateLocalLicense(json);
        return validation.IsSignatureValid && validation.Payload?.Kind == "license"
            ? new PairedLicenseProof(hostId, installationId, json)
            : null;
    }

    public static LicenseValidation Validate(string licenseJson, string installationId,
        DateTime? nowUtc = null, string? verificationKeyPem = null, bool allowRevocation = false)
    {
        SignedLicense? signedLicense;
        try
        {
            signedLicense = JsonSerializer.Deserialize<SignedLicense>(licenseJson, JsonOptions);
        }
        catch (JsonException)
        {
            return Invalid("The selected file is not a valid HisabERP license file.");
        }

        if (signedLicense is null || signedLicense.Payload is null)
        {
            return Invalid("The selected file is empty or invalid.");
        }

        var payload = signedLicense.Payload;
        if (!string.Equals(payload.InstallationId, installationId, StringComparison.Ordinal))
        {
            return Invalid("This license was issued for a different HisabERP installation.");
        }

        if (!Guid.TryParseExact(payload.LicenseId, "N", out _) ||
            payload.ExpiresAtUtc.Kind != DateTimeKind.Utc ||
            payload.IssuedAtUtc.Kind != DateTimeKind.Utc ||
            payload.ExpiresAtUtc <= payload.IssuedAtUtc ||
            string.IsNullOrWhiteSpace(payload.CustomerName) ||
            (payload.ProductId is not null && payload.ProductId != "hisabpro") ||
            (payload.Kind is not ("license" or "owner-reset") && !(allowRevocation && payload.Kind == "revocation")))
        {
            return Invalid("The signed license has invalid or incomplete details.");
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(signedLicense.Signature);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentNullException)
        {
            return Invalid("The license signature is malformed.");
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(verificationKeyPem ?? PublicKeyPem);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        if (!rsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss) &&
            !rsa.VerifyData(JsonSerializer.SerializeToUtf8Bytes(payload, LegacyWindowsJsonOptions), signature,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
        {
            return Invalid("The license signature could not be verified.");
        }

        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var expired = now >= payload.ExpiresAtUtc;
        var daysRemaining = Math.Max(0, (int)Math.Ceiling((payload.ExpiresAtUtc - now).TotalDays));
        var message = expired
            ? "This license has expired. HisabERP is in read-only mode; import a renewed license file."
            : daysRemaining <= 30
                ? $"License for {payload.CustomerName} expires in {daysRemaining} day(s)."
                : $"Licensed to {payload.CustomerName} through {payload.ExpiresAtUtc.AddTicks(-1):yyyy-MM-dd} UTC.";
        return new LicenseValidation(true, expired, daysRemaining, message, payload);
    }

    public static LicenseValidation ValidateForDevice(string licenseJson, string installationId, string deviceId,
        DateTime? nowUtc = null, string? verificationKeyPem = null)
    {
        var validation = Validate(licenseJson, installationId, nowUtc, verificationKeyPem);
        return validation.IsSignatureValid && validation.Payload?.DeviceId is { } boundDevice &&
            !string.Equals(boundDevice, deviceId, StringComparison.Ordinal)
            ? Invalid("This license was activated on another computer. Contact HisabERP support for a new activation code.")
            : validation;
    }

    private static LicenseValidation ValidateLocalLicense(string json)
    {
        var validation = Validate(json, InstallationId);
        if (!validation.IsSignatureValid || validation.Payload?.DeviceId is null) return validation;
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? ValidateForDevice(json, InstallationId, DesktopDeviceIdentity.GetDeviceId())
            : Invalid("This licence was issued for a desktop computer.");
    }

    public static LicenseValidation ImportLicenseFile(string sourcePath)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The selected license file could not be found.", sourcePath);
        }

        return ImportLicenseJson(File.ReadAllText(sourcePath, Encoding.UTF8));
    }

    public static LicenseValidation ImportLicenseJson(string json)
    {
        var validation = ValidateLocalLicense(json);
        if (!validation.IsSignatureValid || validation.Payload?.Kind != "license")
        {
            return validation.Payload?.Kind == "owner-reset"
                ? Invalid("This is an owner recovery file, not a license file.")
                : validation;
        }
        if (validation.IsExpired)
        {
            return validation;
        }

        var temporaryPath = $"{LicensePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporaryPath, json, Encoding.UTF8);
        File.Move(temporaryPath, LicensePath, overwrite: true);
        UniversalLicensing.CheckRevocation(validation.Payload);
        return UniversalLicensing.IsRevoked ? validation with { IsExpired = true, Message = "This licence has been revoked. Request a new renewal." } : validation;
    }

    public static LicenseValidation ImportOwnerRecoveryFile(string sourcePath)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The selected recovery file could not be found.", sourcePath);
        }

        var validation = Validate(File.ReadAllText(sourcePath, Encoding.UTF8), InstallationId);
        if (!validation.IsSignatureValid || validation.Payload?.Kind != "owner-reset")
        {
            return validation.Payload?.Kind == "license"
                ? Invalid("This is a license file, not an owner recovery file.")
                : validation;
        }
        if (validation.IsExpired)
        {
            return validation;
        }

        var settings = DesktopSettingsStore.Load();
        if (settings.ConsumedRecoveryIds.Contains(validation.Payload.LicenseId, StringComparer.Ordinal))
        {
            return Invalid("This owner recovery file has already been used.");
        }

        return validation;
    }

    public static void CompleteOwnerRecovery(string recoveryId)
    {
        var settings = DesktopSettingsStore.Load();
        if (settings.ConsumedRecoveryIds.Contains(recoveryId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("This recovery file has already been used.");
        }

        settings.ConsumedRecoveryIds.Add(recoveryId);
        DesktopSettingsStore.Save(settings);
    }

    public static string Serialize(SignedLicense signedLicense) =>
        JsonSerializer.Serialize(signedLicense, JsonOptions);

    public static SignedLicense Sign(LicensePayload payload, string privateKeyPem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        var signature = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return new SignedLicense(payload, Convert.ToBase64String(signature));
    }

    private static LicenseValidation Invalid(string message) =>
        new(false, false, 0, message, null);
}
