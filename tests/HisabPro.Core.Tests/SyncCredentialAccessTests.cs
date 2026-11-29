using System.Net;
using System.Text.Json;
using HisabPro.Infrastructure.Sync;
using HisabPro.Sync;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class SyncCredentialAccessTests
{
    private sealed class ProtectedSecrets : ISyncSecretStore
    {
        public string? Value { get; set; }
        public bool RequiresAuthorization { get; init; }
        public int InteractiveWrites { get; private set; }
        public int SilentWrites { get; private set; }
        public string? Read() => Value;
        public void Write(string secret) { InteractiveWrites++; Value = secret; }
        public void WriteWithoutUserInteraction(string secret)
        {
            SilentWrites++;
            if (RequiresAuthorization) throw new SyncCredentialAccessException();
            Value = secret;
        }
        public void Delete() => Value = null;
    }

    private static async Task<string> SavedHostAsync()
    {
        await using var originalServer = new LocalPairingServer(IPAddress.Loopback);
        // A changed address/port must be saved before restoring the host connection.
        var invitation = PairingInvitation.CreateLocal("wss://127.0.0.2:0/relay", originalServer.CertificateSha256);
        return JsonSerializer.Serialize(new SyncProfile(true, invitation.Encode(), LocalCertificatePfx: originalServer.CertificatePfx));
    }

    [Fact]
    public async Task AutomaticRestoreUpdatesPairingWithoutRequestingInteractiveCredentialAccess()
    {
        var saved = await SavedHostAsync();
        var secrets = new ProtectedSecrets { Value = saved };
        var service = new DeviceSyncService(findDesktopAddress: () => IPAddress.Loopback) { Secrets = secrets };
        try
        {
            await service.RestoreAsync();
            Assert.True(service.IsPairingReady, service.Status);
            Assert.Equal(0, secrets.InteractiveWrites);
            Assert.Equal(1, secrets.SilentWrites);
            Assert.NotEqual(saved, secrets.Value);
            var updated = JsonSerializer.Deserialize<SyncProfile>(secrets.Value!)!;
            Assert.Equal("127.0.0.1", new Uri(PairingInvitation.Parse(updated.Invitation).RelayUrl).Host);
        }
        finally { await service.DisconnectAsync(); }
    }

    [Fact]
    public async Task MacHostPairingRestoresFromAppStorageWithoutKeychainAuthorization()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"hisabpro-host-sync-{Guid.NewGuid():N}");
        var store = new MacSyncSecretStore(directory);
        store.Write(await SavedHostAsync());
        var service = new DeviceSyncService(findDesktopAddress: () => IPAddress.Loopback)
        {
            Secrets = new MacSyncSecretStore(directory)
        };
        try
        {
            await service.RestoreAsync();
            Assert.True(service.IsPairingReady, service.Status);
            Assert.True(service.IsHost);
            Assert.DoesNotContain("Keychain", service.Status);
            var updated = JsonSerializer.Deserialize<SyncProfile>(store.Read()!)!;
            Assert.Equal("127.0.0.1", new Uri(PairingInvitation.Parse(updated.Invitation).RelayUrl).Host);
        }
        finally
        {
            await service.DisconnectAsync();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DeniedBackgroundAccessPreservesSavedPairingAndManualReconnectCanAuthorizeIt()
    {
        var saved = await SavedHostAsync();
        var secrets = new ProtectedSecrets { Value = saved, RequiresAuthorization = true };
        var service = new DeviceSyncService(findDesktopAddress: () => IPAddress.Loopback) { Secrets = secrets };
        try
        {
            await service.RestoreAsync();
            Assert.False(service.IsPairingReady);
            Assert.Equal(saved, secrets.Value);
            Assert.Equal(0, secrets.InteractiveWrites);
            Assert.Equal(1, secrets.SilentWrites);
            Assert.Contains("sync settings", service.Status);
            Assert.Contains("Reconnect", service.Status);

            await service.ReconnectAsync();
            Assert.True(service.IsPairingReady, service.Status);
            Assert.Equal(1, secrets.InteractiveWrites);
            Assert.Equal(1, secrets.SilentWrites);
            Assert.NotEqual(saved, secrets.Value);
        }
        finally { await service.DisconnectAsync(); }
    }
}
