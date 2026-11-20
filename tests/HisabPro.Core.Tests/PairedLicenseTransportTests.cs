using System.Security.Cryptography;
using System.Text.Json;
using HisabPro.Infrastructure.Licensing;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Relay;
using HisabPro.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class PairedLicenseTransportTests
{
    private sealed class MemorySecrets : ISyncSecretStore
    {
        public string? Value { get; set; }
        public string? Read() => Value;
        public void Write(string secret) => Value = secret;
        public void Delete() => Value = null;
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("expired")]
    [InlineData("tampered")]
    [InlineData("missing")]
    public async Task JoiningVerifiesHostLicenseBeforeStoringPairingOrAccessingBusinessData(string kind)
    {
        var path = Path.Combine(Path.GetTempPath(), "hisabpro-license-transport-" + Guid.NewGuid() + ".db");
        var options = new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.UseWebSockets(); var rooms = new RelayRooms();
        app.Map("/relay/{room}/{device:guid}", rooms.AcceptAsync);
        try
        {
            await using (var setup = new HisabProDbContext(options)) await setup.Database.MigrateAsync();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().Replace("http://", "ws://") + "/relay";
            var invitation = PairingInvitation.Create(address);
            using var signer = RSA.Create(2048);
            var proof = PairedLicenseTests.Sign(signer, invitation.HostId, Guid.NewGuid().ToString("N"), DateTime.UtcNow, expired: kind == "expired");
            if (kind == "tampered") proof = proof with { SignedLicenseJson = proof.SignedLicenseJson.Replace("Test business", "Changed business") };
            var publicKey = signer.ExportSubjectPublicKeyInfoPem();
            var databaseRequests = 0;
            await using var database = new HostedDatabase(() => new(options));
            await using var host = new RelayConnection(invitation)
            {
                IsHost = true,
                HandleRequest = (peer, message) =>
                {
                    if (message.Operation == PairedLicense.Operation)
                        return Task.FromResult(JsonSerializer.Serialize(kind == "missing" ? null : proof));
                    Interlocked.Increment(ref databaseRequests);
                    return database.HandleAsync(peer, message);
                }
            };
            await host.ConnectAsync();
            var secrets = new MemorySecrets { Value = "previous-pairing" };
            var client = new DeviceSyncService((value, expectedHost) => PairedLicense.Validate(value, expectedHost,
                verificationKeyPem: publicKey)) { Secrets = secrets };

            if (kind == "valid")
            {
                await client.JoinAsync(invitation.Encode());
                var stored = JsonSerializer.Deserialize<SyncProfile>(secrets.Value!)!;
                Assert.False(stored.IsHost);
                Assert.Equal(proof, stored.LicenseProof);
                Assert.True(databaseRequests >= 2); // schema/open and close only after verified licensing
                Assert.Contains("desktop license", client.Status);
            }
            else
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => client.JoinAsync(invitation.Encode()));
                Assert.Equal("previous-pairing", secrets.Value);
                Assert.Equal(0, databaseRequests);
            }
        }
        finally { await app.StopAsync(); File.Delete(path); }
    }
}
