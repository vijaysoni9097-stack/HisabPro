using System.Text.Json.Serialization;

namespace HisabPro.Infrastructure.Licensing;

public sealed record LicensePayload(
    string Kind,
    string LicenseId,
    string CustomerName,
    string InstallationId,
    DateTime IssuedAtUtc,
    DateTime ExpiresAtUtc,
    string? OwnerUsername = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DeviceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProductId = null);

public sealed record SignedLicense(LicensePayload Payload, string Signature);

public sealed record LicenseValidation(
    bool IsSignatureValid,
    bool IsExpired,
    int DaysRemaining,
    string Message,
    LicensePayload? Payload)
{
    public bool CanUse => IsSignatureValid;
    public bool IsReadOnly => IsSignatureValid && IsExpired;
    public bool IsExpiringSoon => IsSignatureValid && !IsExpired && DaysRemaining <= 30;
}

public static class LicenseRuntime
{
    private sealed record RuntimeState(bool IsActive, DateTime? ExpiresAtUtc);

    private static volatile RuntimeState current = new(true, null);

    public const string ReadOnlyMessage =
        "This HisabERP licence is expired or revoked. Contact Engineer Square for a renewal.";

    public static bool CanWrite =>
        !UniversalLicensing.IsRevoked && current is { IsActive: true } state &&
        (state.ExpiresAtUtc is null || DateTime.UtcNow < state.ExpiresAtUtc.Value);

    public static void SetLicense(bool isActive, DateTime? expiresAtUtc) =>
        current = new RuntimeState(isActive, expiresAtUtc);
}
