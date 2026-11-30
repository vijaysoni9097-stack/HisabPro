using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using HisabPro.Infrastructure.Licensing;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ActivationClientTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }

    [Fact]
    public async Task ClientVerifiesSignedMachineBoundLicenseBeforeAcceptingIt()
    {
        using var signer = RSA.Create(2048);
        var offer = new ActivationOffer(Guid.NewGuid().ToString("N"), "https://activation.example.test");
        var installation = Guid.NewGuid().ToString("N");
        var device = new string('a', 64);
        var payload = new LicensePayload("license", offer.ActivationId, "Customer", installation,
            DateTime.UtcNow, DateTime.UtcNow.AddYears(1), DeviceId: device);
        var json = LicenseService.Serialize(LicenseService.Sign(payload, signer.ExportPkcs8PrivateKeyPem()));
        using var handler = new Handler(async request =>
        {
            Assert.Equal("https://activation.example.test/v1/activate", request.RequestUri!.ToString());
            var body = await request.Content!.ReadFromJsonAsync<ActivationRequest>();
            Assert.Equal("12345", body!.Code);
            Assert.Equal(device, body.DeviceId);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new ActivationResponse(json, "Activated")) };
        });
        using var http = new HttpClient(handler);
        Assert.Equal(json, await new ActivationClient(http, signer.ExportSubjectPublicKeyInfoPem())
            .RedeemAsync(offer, "12345", installation, device));
    }

    [Theory]
    [InlineData("http://activation.example.test")]
    [InlineData("https://activation.example.test/path")]
    [InlineData("https://user:secret@activation.example.test")]
    [InlineData("https://activation.example.test?token=value")]
    public void InstallerMustUseAnHttpsOrigin(string address)
    {
        Assert.Throws<InvalidOperationException>(() => new ActivationOffer(Guid.NewGuid().ToString("N"), address).Validate());
    }

    [Theory]
    [InlineData("different-device")]
    [InlineData("different-activation")]
    [InlineData("missing-device")]
    [InlineData("expired")]
    [InlineData("invalid-signature")]
    public async Task ClientRejectsLicensesThatDoNotAuthorizeTheRequestedComputer(string mismatch)
    {
        using var signer = RSA.Create(2048);
        var offer = new ActivationOffer(Guid.NewGuid().ToString("N"), "https://activation.example.test");
        var installation = Guid.NewGuid().ToString("N");
        var device = new string('a', 64);
        var payload = new LicensePayload("license", mismatch == "different-activation" ? Guid.NewGuid().ToString("N") : offer.ActivationId,
            "Customer", installation, DateTime.UtcNow.AddDays(-2),
            mismatch == "expired" ? DateTime.UtcNow.AddDays(-1) : DateTime.UtcNow.AddYears(1),
            DeviceId: mismatch == "missing-device" ? null : mismatch == "different-device" ? new string('b', 64) : device);
        var signed = LicenseService.Sign(payload, signer.ExportPkcs8PrivateKeyPem());
        if (mismatch == "invalid-signature") signed = signed with { Payload = signed.Payload with { CustomerName = "Tampered" } };
        var json = LicenseService.Serialize(signed);
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = JsonContent.Create(new ActivationResponse(json, "Activated")) })));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ActivationClient(http, signer.ExportSubjectPublicKeyInfoPem())
            .RedeemAsync(offer, "12345", installation, device));
    }

    [Fact]
    public async Task WebsiteManifestUsesTheEngineerSquareHttpsActivationEndpoint()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("https://www.engineersquare.in/api/hisabpro/activate", request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict));
        }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ActivationClient(http).RedeemAsync(
            new(Guid.NewGuid().ToString("N"), "https://www.engineersquare.in", "/api/hisabpro/activate"),
            "12345", Guid.NewGuid().ToString("N"), new('a', 64)));
    }

    [Fact]
    public async Task OversizedOrMalformedResponsesCannotBecomeALocalLicense()
    {
        var offer = new ActivationOffer(Guid.NewGuid().ToString("N"), "https://activation.example.test");
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(new string('x', 32769)) })));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ActivationClient(http)
            .RedeemAsync(offer, "12345", Guid.NewGuid().ToString("N"), new('a', 64)));
    }

    [Fact]
    public async Task ReuseFailureTellsCustomerToRequestANewCode()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict))));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ActivationClient(http).RedeemAsync(
            new(Guid.NewGuid().ToString("N"), "https://activation.example.test"), "12345", Guid.NewGuid().ToString("N"), new('a', 64)));
        Assert.Contains("another computer", error.Message);
    }
}
