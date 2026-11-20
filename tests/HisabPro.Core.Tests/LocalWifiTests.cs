using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Net.Sockets;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Sync;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class LocalWifiTests
{
    private sealed class MemorySecrets : ISyncSecretStore
    {
        public string? Value;
        public string? Read() => Value;
        public void Write(string secret) => Value = secret;
        public void Delete() => Value = null;
    }
    [Fact]
    public async Task LocalDesktopPairingAdvertisesOnlyAWorkingPinnedConnectionAndKeepsPrivateCertificateOffQr()
    {
        var secrets = new MemorySecrets();
        var service = new DeviceSyncService { Secrets = secrets };
        try
        {
            await service.CreateLocalHostAsync(IPAddress.Loopback);
            Assert.True(service.IsPairingReady, service.Status);
            Assert.True(service.IsLocalWifi);
            var stored = JsonSerializer.Deserialize<SyncProfile>(secrets.Value!)!;
            Assert.NotNull(stored.LocalCertificatePfx);
            var invitation = PairingInvitation.Parse(service.PairingKey!);
            Assert.True(invitation.IsLocalWifi);
            Assert.Equal(2, invitation.Version);
            Assert.DoesNotContain(stored.LocalCertificatePfx!, service.PairingKey!);
            var qrPayload = Encoding.UTF8.GetString(Convert.FromBase64String(service.PairingKey!["hisabpro:pair:".Length..]));
            Assert.DoesNotContain(stored.LocalCertificatePfx!, qrPayload);
            Assert.DoesNotContain("LocalCertificatePfx", qrPayload);
            await using var phone = new RelayConnection(invitation);
            await phone.ConnectAsync(); await phone.WaitForHostAsync();
            Assert.NotEqual(Guid.Empty, phone.RemotePeer);
        }
        finally { await service.DisconnectAsync(); }
        Assert.Null(service.PairingKey);
    }

    [Fact]
    public async Task PurchaseStockHistoryAndLicenseProofWorkWithoutAnyHostedRelay()
    {
        var path = Path.Combine(Path.GetTempPath(), "hisabpro-local-test-" + Guid.NewGuid() + ".db");
        var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False;Foreign Keys=True").Options;
        HisabProDbContext Local() => new(options);
        try
        {
            await using (var setup = Local()) await setup.Database.MigrateAsync();
            await using var server = new LocalPairingServer(IPAddress.Loopback);
            var invitation = PairingInvitation.CreateLocal(server.Endpoint, server.CertificateSha256);
            server.Start(invitation);
            using var signer = RSA.Create(2048);
            var proof = PairedLicenseTests.Sign(signer, invitation.HostId, Guid.NewGuid().ToString("N"), DateTime.UtcNow);
            await using var database = new HostedDatabase(Local);
            await using var desktop = new RelayConnection(invitation)
            {
                IsHost = true,
                HandleRequest = (peer, message) => message.Operation == PairedLicense.Operation
                    ? Task.FromResult(JsonSerializer.Serialize(proof)) : database.HandleAsync(peer, message)
            };
            await desktop.ConnectAsync(); await desktop.WaitForHostAsync();
            await using var phone = new RelayConnection(PairingInvitation.Parse(invitation.Encode()));
            await phone.ConnectAsync(); await phone.WaitForHostAsync();
            Assert.Equal(desktop.DeviceId, phone.RemotePeer);
            var verified = await PairedLicense.FetchAsync(phone, invitation.HostId,
                (value, host) => PairedLicense.Validate(value, host, verificationKeyPem: signer.ExportSubjectPublicKeyInfoPem()));
            Assert.Equal(proof, verified);
            HisabProDbContext Remote() => new(new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite(
                new RemoteDatabaseConnection(new RelayDatabase(phone), database.SchemaId), contextOwnsConnection: true).Options);
            var purchase = new PurchasesViewModel(Remote, () => true);
            await purchase.LoadAsync(); purchase.SupplierName = "Local supplier";
            purchase.SellerStateCode = "27"; purchase.SupplierStateCode = "27";
            purchase.AddNewItemCommand.Execute(null);
            var line = Assert.Single(purchase.Lines); line.ItemName = "Wi-Fi item"; line.Quantity = 5; line.UnitPrice = 12; line.SellingPrice = 20;
            await purchase.SavePurchaseCommand.ExecuteAsync(null);
            Assert.False(purchase.HasError, purchase.ErrorMessage);
            await using var check = Local();
            Assert.Equal(60, (await check.PurchaseInvoices.SingleAsync()).GrandTotal);
            Assert.Equal(5, (await check.StockMovements.SingleAsync()).QuantityInBaseUnit);
            var stock = new ProductStockViewModel(Remote, () => true); await stock.LoadAsync();
            Assert.Equal(5, Assert.Single(stock.Products).StockOnHand);
            await purchase.ShowHistoryCommand.ExecuteAsync(null); Assert.Single(purchase.RecentPurchases);
            var sales = new SalesViewModel(Remote, () => true, _ => Task.CompletedTask);
            await sales.LoadAsync(); sales.ApplyGst = false; sales.SelectedProduct = Assert.Single(sales.Products);
            sales.AddSelectedProductCommand.Execute(null); Assert.Single(sales.Lines).Quantity = 2; sales.AmountPaid = 40;
            await sales.SaveInvoiceCommand.ExecuteAsync(null);
            Assert.False(sales.HasError, sales.ErrorMessage);
            Assert.Equal(40, (await check.SalesInvoices.SingleAsync()).GrandTotal);
            await stock.LoadAsync(); Assert.Equal(3, Assert.Single(stock.Products).StockOnHand);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task FailedRelaySetupDoesNotPublishAKeyOrReplaceWorkingLocalPairing()
    {
        var reservation = new TcpListener(IPAddress.Loopback, 0); reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port; reservation.Stop();
        var unavailable = $"ws://127.0.0.1:{port}/relay";
        var secrets = new MemorySecrets { Value = "unchanged" };
        var service = new DeviceSyncService { Secrets = secrets };
        await Assert.ThrowsAsync<RelayUnavailableException>(() => service.CreateHostAsync(unavailable));
        Assert.Null(service.PairingKey); Assert.False(service.IsConfigured); Assert.Equal("unchanged", secrets.Value);
        try
        {
            await service.CreateLocalHostAsync(IPAddress.Loopback);
            var workingKey = service.PairingKey; var workingSettings = secrets.Value;
            await Assert.ThrowsAsync<RelayUnavailableException>(() => service.CreateHostAsync(unavailable));
            Assert.True(service.IsPairingReady);
            Assert.Equal(workingKey, service.PairingKey); Assert.Equal(workingSettings, secrets.Value);
        }
        finally { await service.DisconnectAsync(); }
    }

    [Fact]
    public async Task RejectsAnotherCertificateAndWrongRoomCredentials()
    {
        await using var server = new LocalPairingServer(IPAddress.Loopback);
        var invitation = PairingInvitation.CreateLocal(server.Endpoint, server.CertificateSha256); server.Start(invitation);
        await using var badCertificate = new RelayConnection(invitation with { CertificateSha256 = new string('0', 64) });
        var rejected = await Assert.ThrowsAsync<IOException>(() => badCertificate.ConnectAsync());
        Assert.Contains("security identity", rejected.Message);
        await using var badCapability = new RelayConnection(invitation with { RoomCapability = new string('0', 64) });
        await Assert.ThrowsAsync<IOException>(() => badCapability.ConnectAsync());
    }

    [Fact]
    public async Task PersistedCertificateAllowsExistingPhoneInvitationAfterDesktopServerRestart()
    {
        PairingInvitation invitation; string privateCertificate; int port;
        await using (var first = new LocalPairingServer(IPAddress.Loopback))
        {
            invitation = PairingInvitation.CreateLocal(first.Endpoint, first.CertificateSha256);
            privateCertificate = first.CertificatePfx; port = new Uri(first.Endpoint).Port;
        }
        await using var restarted = new LocalPairingServer(IPAddress.Loopback, port, privateCertificate);
        Assert.Equal(invitation.CertificateSha256, restarted.CertificateSha256); restarted.Start(invitation);
        await using var desktop = new RelayConnection(invitation) { IsHost = true };
        await desktop.ConnectAsync(); await desktop.WaitForHostAsync();
        await using var phone = new RelayConnection(PairingInvitation.Parse(invitation.Encode()));
        await phone.ConnectAsync(); await phone.WaitForHostAsync();
        Assert.Equal(desktop.DeviceId, phone.RemotePeer);
    }

    [Theory]
    [InlineData("wss://sync.yourdomain.com/relay")]
    [InlineData("wss://your-relay-address/relay")]
    [InlineData("wss://example.com/relay")]
    public void ExampleInternetAddressesAreRejectedBeforeNetworking(string address)
    {
        var error = Assert.Throws<RelayConfigurationException>(() => PairingInvitation.Create(address));
        Assert.Contains("example", error.Message);
    }

    [Fact]
    public void LocalInvitationRequiresPrivateAddressAndCertificatePin()
    {
        Assert.Throws<FormatException>(() => PairingInvitation.CreateLocal("wss://8.8.8.8:1234/relay", new string('0',64)));
        Assert.Throws<FormatException>(() => PairingInvitation.CreateLocal("wss://192.168.1.2:1234/relay", "missing"));
        var local = PairingInvitation.CreateLocal("wss://192.168.1.2:1234/relay", new string('A',64));
        Assert.Equal(local, PairingInvitation.Parse(local.Encode()));
        Assert.False(LocalNetworkAddress.IsPrivateAddress("172.32.1.2"));
        Assert.True(LocalNetworkAddress.IsPrivateAddress("172.16.1.2"));
    }
}
