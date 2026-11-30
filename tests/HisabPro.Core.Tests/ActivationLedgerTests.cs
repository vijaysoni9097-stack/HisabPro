using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HisabPro.Activation;
using HisabPro.Infrastructure.Licensing;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ActivationLedgerTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"hisabpro-activation-{Guid.NewGuid():N}");
    private readonly RSA signer = RSA.Create(2048);
    private readonly byte[] codeKey = RandomNumberGenerator.GetBytes(32);
    private DateTime now = DateTime.UtcNow;
    private ActivationLedger Ledger => new(Path.Combine(directory, "activation.db"), codeKey, signer.ExportPkcs8PrivateKeyPem(), () => now);
    private static readonly string DeviceA = new('a', 64);
    private static readonly string DeviceB = new('b', 64);
    private static readonly string InstallationA = Guid.NewGuid().ToString("N");
    private static readonly string InstallationB = Guid.NewGuid().ToString("N");
    private IssuedActivation Issue(ActivationLedger ledger) => ledger.Issue("Sample Shop", now.AddYears(1), "https://activation.example.test");
    private static ActivationRequest Request(IssuedActivation issued, string? device = null, string? installation = null) =>
        new(issued.Offer.ActivationId, issued.Code, installation ?? InstallationA, device ?? DeviceA);

    [Fact]
    public void CodeClaimsOneComputerAndRetryReturnsTheSameOfflineLicenseAfterServerRestart()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        Assert.True(ActivationRequest.IsFiveDigitCode(issued.Code));
        var first = ledger.Redeem(Request(issued));
        Assert.Equal(200, first.StatusCode);
        var validation = LicenseService.ValidateForDevice(first.Response.LicenseJson!, InstallationA, DeviceA,
            now, signer.ExportSubjectPublicKeyInfoPem());
        Assert.True(validation.IsSignatureValid, validation.Message);
        Assert.False(validation.IsExpired);
        Assert.Equal(issued.Offer.ActivationId, validation.Payload!.LicenseId);

        var restarted = Ledger;
        Assert.Equal(first.Response.LicenseJson, restarted.Redeem(Request(issued)).Response.LicenseJson);
        Assert.Equal(409, restarted.Redeem(Request(issued, DeviceB, InstallationB)).StatusCode);
        Assert.False(LicenseService.ValidateForDevice(first.Response.LicenseJson!, InstallationA, DeviceB,
            now, signer.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }

    [Fact]
    public async Task ConcurrentComputersCannotBothClaimOneCode()
    {
        var firstServer = Ledger;
        var secondServer = Ledger;
        var issued = Issue(firstServer);
        using var ready = new Barrier(2);
        var attempts = new[]
        {
            Task.Run(() => { ready.SignalAndWait(); return firstServer.Redeem(Request(issued)); }),
            Task.Run(() => { ready.SignalAndWait(); return secondServer.Redeem(Request(issued, DeviceB, InstallationB)); })
        };
        var results = await Task.WhenAll(attempts);
        Assert.Equal(new[] { 200, 409 }, results.Select(result => result.StatusCode).Order().ToArray());
    }

    [Fact]
    public void WrongCodeAndDifferentInstallerDoNotConsumeTheValidCode()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        var wrong = issued.Code == "10000" ? "10001" : "10000";
        Assert.Equal(403, ledger.Redeem(Request(issued) with { Code = wrong }).StatusCode);
        Assert.Equal(403, ledger.Redeem(Request(issued) with { ActivationId = Guid.NewGuid().ToString("N") }).StatusCode);
        Assert.Equal(200, ledger.Redeem(Request(issued)).StatusCode);
    }

    [Fact]
    public void GuessingLimitsAreDurableAndCannotBeBypassedByChangingComputers()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        var wrong = issued.Code == "10000" ? "10001" : "10000";
        for (var attempt = 1; attempt <= 5; attempt++)
            Assert.Equal(attempt == 5 ? 429 : 403, ledger.Redeem(Request(issued) with { Code = wrong }).StatusCode);
        Assert.Equal(429, Ledger.Redeem(Request(issued, DeviceB, InstallationB)).StatusCode);
        now = now.AddMinutes(16);
        Assert.Equal(200, Ledger.Redeem(Request(issued)).StatusCode);
    }

    [Fact]
    public void RepeatedGuessingEventuallyDisablesTheReference()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        var wrong = issued.Code == "10000" ? "10001" : "10000";
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            var result = Ledger.Redeem(Request(issued) with { Code = wrong });
            Assert.Equal(attempt == 20 ? 410 : attempt % 5 == 0 ? 429 : 403, result.StatusCode);
            if (attempt % 5 == 0) now = now.AddMinutes(16);
        }
        Assert.Equal(410, Ledger.Redeem(Request(issued)).StatusCode);
    }

    [Fact]
    public void ExpiredAndRevokedCodesCannotActivateAndLicenseExpiryIsEnforced()
    {
        var ledger = Ledger;
        var expired = Issue(ledger);
        var revoked = Issue(ledger);
        var activated = Issue(ledger);
        Assert.True(ledger.Revoke(revoked.Offer.ActivationId));
        Assert.Equal(410, ledger.Redeem(Request(revoked)).StatusCode);
        Assert.Equal(200, ledger.Redeem(Request(activated)).StatusCode);
        now = now.AddDays(8);
        Assert.Equal(410, ledger.Redeem(Request(expired)).StatusCode);
        Assert.Equal(200, ledger.Redeem(Request(activated)).StatusCode);
        now = now.AddYears(2);
        Assert.Equal(410, ledger.Redeem(Request(activated)).StatusCode);
    }

    [Fact]
    public void CleanUserProfileOnSameWindowsComputerCanRecoverButOtherComputersCannot()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        Assert.Equal(200, ledger.Redeem(Request(issued)).StatusCode);
        var recovered = ledger.Redeem(Request(issued, installation: InstallationB));
        Assert.Equal(200, recovered.StatusCode);
        Assert.True(LicenseService.ValidateForDevice(recovered.Response.LicenseJson!, InstallationB, DeviceA,
            now, signer.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        Assert.Equal(409, ledger.Redeem(Request(issued, DeviceB, InstallationB)).StatusCode);
    }

    [Fact]
    public void DatabaseDoesNotStorePlaintextCodesAndNeverReissuesAnExistingNumber()
    {
        var ledger = Ledger;
        var codes = Enumerable.Range(0, 30).Select(_ => Issue(ledger).Code).ToArray();
        Assert.Equal(codes.Length, codes.Distinct().Count());
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "activation.db"), Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT CodeHash FROM Activations;";
        using var reader = command.ExecuteReader();
        while (reader.Read()) Assert.Equal(32, ((byte[])reader[0]).Length);
    }

    [Fact]
    public void ReplacingCodeHashKeyCannotSilentlyEnableReissuingOldNumbers()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        Assert.Throws<InvalidOperationException>(() => new ActivationLedger(Path.Combine(directory, "activation.db"),
            RandomNumberGenerator.GetBytes(32), signer.ExportPkcs8PrivateKeyPem(), () => now));
        Assert.Equal(200, ledger.Redeem(Request(issued)).StatusCode);
    }

    [Fact]
    public void SigningFailureDoesNotConsumeCode()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        var brokenSigner = new ActivationLedger(Path.Combine(directory, "activation.db"), codeKey, "invalid private key", () => now);
        Assert.ThrowsAny<ArgumentException>(() => brokenSigner.Redeem(Request(issued)));
        Assert.Equal(200, ledger.Redeem(Request(issued)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234")]
    [InlineData("01234")]
    [InlineData("123456")]
    [InlineData("１２３４５")]
    [InlineData("abcde")]
    public void MalformedCodesCannotConsumeAnActivation(string code)
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        Assert.Equal(400, ledger.Redeem(Request(issued) with { Code = code }).StatusCode);
        Assert.Equal(200, ledger.Redeem(Request(issued)).StatusCode);
    }

    [Fact]
    public async Task HttpEndpointActivatesOneComputerRejectsReuseAndLimitsRequests()
    {
        var ledger = Ledger;
        var issued = Issue(ledger);
        await using var app = ActivationServer.Create(ledger);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var http = new HttpClient { BaseAddress = new Uri(address) };
        using var first = await http.PostAsJsonAsync("/v1/activate", Request(issued));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        var result = await first.Content.ReadFromJsonAsync<ActivationResponse>();
        Assert.True(LicenseService.ValidateForDevice(result!.LicenseJson!, InstallationA, DeviceA, now,
            signer.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
        using var second = await http.PostAsJsonAsync("/v1/activate", Request(issued, DeviceB, InstallationB));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        for (var attempt = 0; attempt < 28; attempt++)
        {
            using var response = await http.PostAsJsonAsync("/v1/activate", Request(issued));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var throttled = await http.PostAsJsonAsync("/v1/activate", Request(issued));
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        using var health = await http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public void ExistingOfflineLicenseSignaturesRemainCompatible()
    {
        var id = Guid.NewGuid().ToString("N");
        var oldPayload = new { Kind = "license", LicenseId = id, CustomerName = "Existing Shop", InstallationId = InstallationA,
            IssuedAtUtc = now, ExpiresAtUtc = now.AddYears(1), OwnerUsername = (string?)null };
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(oldPayload, options);
        var signature = Convert.ToBase64String(signer.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        var json = JsonSerializer.Serialize(new { Payload = oldPayload, Signature = signature }, options);
        Assert.True(LicenseService.Validate(json, InstallationA, now, signer.ExportSubjectPublicKeyInfoPem()).IsSignatureValid);
    }

    public void Dispose()
    {
        signer.Dispose();
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
