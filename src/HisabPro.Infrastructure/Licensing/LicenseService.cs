using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HisabPro.Infrastructure.Persistence;

namespace HisabPro.Infrastructure.Licensing;

public static class LicenseService
{
    private const string PublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAyFS1Q0yIIG8DQUR5mcA+
        XmX7LuIKDT5ao1jR3IiGgvQ/JoRuNqSixQ1keyj4fxGpuHtCD1VR/IRxTIMymQeM
        rr+wKQgJcyNFialuhCnLbaSIvFTZtoeE2MVt0r68QP0K+Tjes4x+GfkSZiXFo5hD
        UCoJ13UkffRrsbjBVF9RIClFmz4NQZ4F4r3GmfLqQvqT9ADbfhivVlc5/pTO+TnH
        6X+brkJ57pHp9T+zdQ8zOb007g0L0AaTzJ3MWltPaGasQxdZpyuaV6WN6oyk0jmK
        HmKLoR2eEwRnhBzvtcK8ZZwwQ9gOb91pvGYJtunkQ0dueIzFOzrgu68tfCus5vYx
        UvAMg2S7B5913bZqt4aqEHYcQtSlE1aoW4EecWeqUW1pMnJ2puxc+mDjb2hhSeT4
        74Pk/B+Jm0llXkgyuqVxKI9uavmqWa2y+F0yfqfPxsprLd5fa9vC+VL4EfyKEr5j
        AVzTBZpM0auaPJzZh8i00bd0KkVJkXtFNLgitqxJYWNpAgMBAAE=
        -----END PUBLIC KEY-----
        """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly string LicensePath =
        Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "license.json");

    public static string InstallationId
    {
        get
        {
            var settings = DesktopSettingsStore.Load();
            if (string.IsNullOrWhiteSpace(settings.InstallationId))
            {
                settings.InstallationId = Guid.NewGuid().ToString("N");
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
            return Validate(File.ReadAllText(LicensePath), InstallationId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Invalid($"The local license file could not be read: {exception.Message}");
        }
    }

    public static PairedLicenseProof? GetPairingProof(Guid hostId)
    {
        if (!File.Exists(LicensePath)) return null;
        var json = File.ReadAllText(LicensePath, Encoding.UTF8);
        var installationId = InstallationId;
        var validation = Validate(json, installationId);
        return validation.IsSignatureValid && validation.Payload?.Kind == "license"
            ? new PairedLicenseProof(hostId, installationId, json)
            : null;
    }

    public static LicenseValidation Validate(string licenseJson, string installationId,
        DateTime? nowUtc = null, string? verificationKeyPem = null)
    {
        SignedLicense? signedLicense;
        try
        {
            signedLicense = JsonSerializer.Deserialize<SignedLicense>(licenseJson, JsonOptions);
        }
        catch (JsonException)
        {
            return Invalid("The selected file is not a valid HisabPro license file.");
        }

        if (signedLicense is null || signedLicense.Payload is null)
        {
            return Invalid("The selected file is empty or invalid.");
        }

        var payload = signedLicense.Payload;
        if (!string.Equals(payload.InstallationId, installationId, StringComparison.Ordinal))
        {
            return Invalid("This license was issued for a different HisabPro installation.");
        }

        if (!Guid.TryParseExact(payload.LicenseId, "N", out _) ||
            payload.ExpiresAtUtc.Kind != DateTimeKind.Utc ||
            payload.IssuedAtUtc.Kind != DateTimeKind.Utc ||
            payload.ExpiresAtUtc <= payload.IssuedAtUtc ||
            string.IsNullOrWhiteSpace(payload.CustomerName) ||
            payload.Kind is not ("license" or "owner-reset"))
        {
            return Invalid("The signed license has invalid or incomplete details.");
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(signedLicense.Signature);
        }
        catch (FormatException)
        {
            return Invalid("The license signature is malformed.");
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(verificationKeyPem ?? PublicKeyPem);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        if (!rsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256,
                RSASignaturePadding.Pss))
        {
            return Invalid("The license signature could not be verified.");
        }

        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var expired = now >= payload.ExpiresAtUtc;
        var daysRemaining = Math.Max(0, (int)Math.Ceiling((payload.ExpiresAtUtc - now).TotalDays));
        var message = expired
            ? "This license has expired. HisabPro is in read-only mode; import a renewed license file."
            : daysRemaining <= 30
                ? $"License for {payload.CustomerName} expires in {daysRemaining} day(s)."
                : $"Licensed to {payload.CustomerName} through {payload.ExpiresAtUtc.AddTicks(-1):yyyy-MM-dd} UTC.";
        return new LicenseValidation(true, expired, daysRemaining, message, payload);
    }

    public static LicenseValidation ImportLicenseFile(string sourcePath)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The selected license file could not be found.", sourcePath);
        }

        var json = File.ReadAllText(sourcePath, Encoding.UTF8);
        var validation = Validate(json, InstallationId);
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
        return validation;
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
