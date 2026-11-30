using System.Security.Cryptography;
using System.Text;
using HisabPro.Infrastructure.Sync;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class MacSyncSecretStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"hisabpro-sync-{Guid.NewGuid():N}");
    private string ProfilePath => Path.Combine(directory, "sync-profile.encrypted");
    private string KeyPath => Path.Combine(directory, "sync-profile.key");

    [Fact]
    public void UnpairedReadDoesNotCreateAnyFilesOrRequestAuthorization()
    {
        Assert.Null(new MacSyncSecretStore(directory).Read());
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void PairingSurvivesReopeningWithoutStoringPlaintext()
    {
        const string secret = "private-pairing-invitation-and-certificate-秘密";
        new MacSyncSecretStore(directory).Write(secret);
        Assert.Equal(secret, new MacSyncSecretStore(directory).Read());
        Assert.DoesNotContain(secret, Encoding.UTF8.GetString(File.ReadAllBytes(ProfilePath)));
        Assert.Equal(32, File.ReadAllBytes(KeyPath).Length);
        Assert.Equal(2, Directory.GetFiles(directory).Length);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ProfilePath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(KeyPath));
        }
    }

    [Fact]
    public void BackgroundUpdatesReuseKeyAndUseFreshNonces()
    {
        ISyncSecretStore store = new MacSyncSecretStore(directory);
        store.Write("same pairing");
        var first = File.ReadAllBytes(ProfilePath);
        var key = File.ReadAllBytes(KeyPath);
        store.WriteWithoutUserInteraction("same pairing");
        Assert.False(first.SequenceEqual(File.ReadAllBytes(ProfilePath)));
        Assert.Equal(key, File.ReadAllBytes(KeyPath));
        store.WriteWithoutUserInteraction("updated pairing");
        Assert.Equal("updated pairing", new MacSyncSecretStore(directory).Read());
    }

    [Fact]
    public void TamperedPairingIsRejectedAndPreserved()
    {
        var store = new MacSyncSecretStore(directory);
        store.Write("saved pairing");
        var data = File.ReadAllBytes(ProfilePath);
        data[^1] ^= 1;
        File.WriteAllBytes(ProfilePath, data);
        Assert.ThrowsAny<CryptographicException>(() => store.Read());
        Assert.Equal(data, File.ReadAllBytes(ProfilePath));
    }

    [Fact]
    public async Task MissingKeyDoesNotReplaceSavedPairingOrOpenAnotherBusiness()
    {
        var store = new MacSyncSecretStore(directory);
        store.Write("saved pairing");
        var saved = File.ReadAllBytes(ProfilePath);
        File.Delete(KeyPath);
        var service = new DeviceSyncService { Secrets = store };
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RestoreAsync());
        Assert.Throws<InvalidOperationException>(() => store.Write("replacement"));
        Assert.False(service.IsConfigured);
        Assert.Equal(saved, File.ReadAllBytes(ProfilePath));
        Assert.False(File.Exists(KeyPath));
    }

    [Fact]
    public void TruncatedOrUnrecognizedProfilesAreRejected()
    {
        var store = new MacSyncSecretStore(directory);
        store.Write("saved pairing");
        File.WriteAllBytes(ProfilePath, [1, 2, 3]);
        Assert.Throws<CryptographicException>(() => store.Read());
        File.WriteAllBytes(ProfilePath, new byte[64]);
        Assert.Throws<CryptographicException>(() => store.Read());
    }

    [Fact]
    public void DisconnectClearsSavedPairingAndAllowsFreshSetup()
    {
        var store = new MacSyncSecretStore(directory);
        store.Write("original pairing");
        store.Delete();
        store.Delete();
        Assert.Null(new MacSyncSecretStore(directory).Read());
        store.Write("new pairing");
        Assert.Equal("new pairing", new MacSyncSecretStore(directory).Read());
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
