using System.Security.Cryptography;
using System.Text.Json;
using HisabPro.Infrastructure.Licensing;
using Xunit;

namespace HisabPro.Core.Tests;

public class LicenseNewlineCompatibilityTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void WebsiteAndLegacyWindowsReceiptsVerifyOnEveryPlatform(string newline)
    {
        using var rsa = RSA.Create(2048);
        var payload = Payload();
        var json = Receipt(payload, rsa, newline);
        var result = LicenseService.ValidateForDevice(json, payload.InstallationId, payload.DeviceId!, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem());
        Assert.True(result.IsSignatureValid, result.Message);
        Assert.False(result.IsExpired);
        Assert.Equal(payload, result.Payload);
        Assert.False(LicenseService.ValidateForDevice(json, payload.InstallationId, new string('b', 64), verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        Assert.False(LicenseService.ValidateForDevice(json, Guid.NewGuid().ToString("N"), payload.DeviceId!, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }

    [Fact]
    public void WebsiteLfSignatureReproducesOldWindowsFailureAndNewVerifierAcceptsIt()
    {
        using var rsa = RSA.Create(2048); var payload = Payload();
        var json = Receipt(payload, rsa, "\n");
        var signed = JsonSerializer.Deserialize<SignedLicense>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var oldWindowsBytes = JsonSerializer.SerializeToUtf8Bytes(payload, Options("\r\n"));
        Assert.False(rsa.VerifyData(oldWindowsBytes, Convert.FromBase64String(signed.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        Assert.True(LicenseService.ValidateForDevice(json, payload.InstallationId, payload.DeviceId!, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void CompatibilityDoesNotAllowChangedPayloadWrongProductOrExpiredEntitlement(string newline)
    {
        using var rsa = RSA.Create(2048); var payload = Payload();
        var json = Receipt(payload, rsa, newline);
        var altered = json.Replace("QA Shop", "Other Shop", StringComparison.Ordinal);
        Assert.False(LicenseService.Validate(altered, payload.InstallationId, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        var wrongProduct = Receipt(payload with { ProductId = "karivo" }, rsa, newline);
        Assert.False(LicenseService.Validate(wrongProduct, payload.InstallationId, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        var expired = LicenseService.Validate(json, payload.InstallationId, payload.ExpiresAtUtc, rsa.ExportSubjectPublicKeyInfoPem());
        Assert.True(expired.IsSignatureValid); Assert.True(expired.IsReadOnly);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void SignedRevocationKeepsItsKindAndDeviceChecks(string newline)
    {
        using var rsa = RSA.Create(2048); var payload = Payload() with { Kind = "revocation" };
        var json = Receipt(payload, rsa, newline);
        Assert.False(LicenseService.Validate(json, payload.InstallationId, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        Assert.True(LicenseService.Validate(json, payload.InstallationId, verificationKeyPem: rsa.ExportSubjectPublicKeyInfoPem(), allowRevocation: true).IsSignatureValid);
    }

    [Fact]
    public void NewSignaturesAndSerializedFilesAlwaysUseCanonicalLf()
    {
        using var rsa = RSA.Create(2048); var payload = Payload();
        var signed = LicenseService.Sign(payload, rsa.ExportPkcs8PrivateKeyPem());
        Assert.True(rsa.VerifyData(JsonSerializer.SerializeToUtf8Bytes(payload, Options("\n")), Convert.FromBase64String(signed.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        Assert.DoesNotContain("\r", LicenseService.Serialize(signed));
    }

    private static LicensePayload Payload() => new("license", Guid.NewGuid().ToString("N"), "QA Shop", Guid.NewGuid().ToString("N"),
        DateTime.UtcNow, DateTime.UtcNow.AddYears(1), DeviceId: new string('a', 64), ProductId: "hisabpro");
    private static JsonSerializerOptions Options(string newline) => new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, NewLine = newline };
    private static string Receipt(LicensePayload payload, RSA rsa, string newline)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Options(newline));
        var signature = rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return JsonSerializer.Serialize(new SignedLicense(payload, Convert.ToBase64String(signature)), Options("\n"));
    }
}
