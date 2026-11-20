using System.Security.Cryptography;
using System.Text.Json;
using HisabPro.Infrastructure.Licensing;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class PairedLicenseTests : IDisposable
{
    private readonly RSA signer = RSA.Create(2048);
    private readonly Guid hostId = Guid.NewGuid();
    private readonly string installationId = Guid.NewGuid().ToString("N");
    private readonly DateTime now = new(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    internal static PairedLicenseProof Sign(RSA key, Guid host, string installation, DateTime now, bool expired = false, string kind = "license")
    {
        var payload = new LicensePayload(kind, Guid.NewGuid().ToString("N"), "Test business", installation,
            now.AddDays(-60), expired ? now.AddDays(-1) : now.AddDays(30));
        var signature = key.SignData(JsonSerializer.SerializeToUtf8Bytes(payload, Options), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return new(host, installation, JsonSerializer.Serialize(new SignedLicense(payload, Convert.ToBase64String(signature)), Options));
    }

    [Fact]
    public void PairedBusinessUsesOriginalSignatureAndExpiryWithoutTransferringStandaloneLicense()
    {
        var proof = Sign(signer, hostId, installationId, now);
        var result = PairedLicense.Validate(proof, hostId, now, signer.ExportSubjectPublicKeyInfoPem());
        Assert.True(result.IsSignatureValid, result.Message);
        Assert.False(result.IsExpired);
        Assert.Equal(installationId, result.Payload!.InstallationId);
        Assert.Equal(now.AddDays(30), result.Payload.ExpiresAtUtc);
        Assert.Contains("desktop license", result.Message);
        Assert.False(LicenseService.Validate(proof.SignedLicenseJson, "different-phone-installation", now,
            signer.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }

    [Fact]
    public void ExpiredHostLicenseRemainsReadOnlyAndRenewalIsVerified()
    {
        var expired = Sign(signer, hostId, installationId, now, expired: true);
        var result = PairedLicense.Validate(expired, hostId, now, signer.ExportSubjectPublicKeyInfoPem());
        Assert.True(result.IsSignatureValid);
        Assert.True(result.IsReadOnly);
        Assert.Equal(0, result.DaysRemaining);
        var renewed = PairedLicense.Validate(Sign(signer, hostId, installationId, now), hostId, now,
            signer.ExportSubjectPublicKeyInfoPem());
        Assert.True(renewed.IsSignatureValid);
        Assert.False(renewed.IsReadOnly);
    }

    [Theory]
    [InlineData("different-business")]
    [InlineData("different-installation")]
    [InlineData("tampered")]
    [InlineData("recovery")]
    [InlineData("malformed")]
    [InlineData("null-signature")]
    public void RejectsProofsThatCannotAuthorizeThisPairedBusiness(string kind)
    {
        var proof = Sign(signer, hostId, installationId, now, kind: kind == "recovery" ? "owner-reset" : "license");
        proof = kind switch
        {
            "different-business" => proof with { HostId = Guid.NewGuid() },
            "different-installation" => proof with { InstallationId = "wrong" },
            "tampered" => proof with { SignedLicenseJson = proof.SignedLicenseJson.Replace("Test business", "Altered business") },
            "malformed" => proof with { SignedLicenseJson = "not a license" },
            "null-signature" => proof with { SignedLicenseJson = JsonSerializer.Serialize(new SignedLicense(
                new("license", Guid.NewGuid().ToString("N"), "Test business", installationId, now.AddDays(-1), now.AddDays(1)), null!), Options) },
            _ => proof
        };
        Assert.False(PairedLicense.Validate(proof, hostId, now, signer.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }

    [Fact]
    public void MissingProofDoesNotActivateADevice()
    {
        Assert.False(PairedLicense.Validate(null, hostId).IsSignatureValid);
        Assert.False(PairedLicense.Validate(Sign(signer, hostId, installationId, now), Guid.Empty).IsSignatureValid);
    }

    public void Dispose() => signer.Dispose();
}
