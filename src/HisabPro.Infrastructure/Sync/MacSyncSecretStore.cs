using System.Security.Cryptography;
using System.Text;

namespace HisabPro.Infrastructure.Sync;

// App-managed storage deliberately never opens the macOS login Keychain.
// Both the encrypted profile and its installation key are private to this OS user.
internal sealed class MacSyncSecretStore(string directory) : ISyncSecretStore
{
    private static readonly object gate = new();
    private static readonly byte[] Header = "HPS1"u8.ToArray();
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int DataOffset = 4 + NonceSize + TagSize;
    private string ProfilePath => Path.Combine(directory, "sync-profile.encrypted");
    private string KeyPath => Path.Combine(directory, "sync-profile.key");

    public string? Read()
    {
        lock (gate)
        {
            if (!File.Exists(ProfilePath)) return null;
            var data = File.ReadAllBytes(ProfilePath);
            if (data.Length < DataOffset || !data.AsSpan(0, Header.Length).SequenceEqual(Header))
                throw new CryptographicException("Saved sync settings are damaged. Set up sync again in Sync devices.");
            var key = ReadKey();
            var plaintext = new byte[data.Length - DataOffset];
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(data.AsSpan(4, NonceSize), data.AsSpan(DataOffset),
                    data.AsSpan(4 + NonceSize, TagSize), plaintext, Header);
                return Encoding.UTF8.GetString(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    public void Write(string secret)
    {
        lock (gate)
        {
            Directory.CreateDirectory(directory);
            if (!File.Exists(KeyPath) && !File.Exists(ProfilePath))
            {
                var generated = RandomNumberGenerator.GetBytes(32);
                try
                {
                    try { WritePrivateFile(KeyPath, generated, overwrite: false); }
                    catch (IOException) when (File.Exists(KeyPath)) { /* Another app instance created it. */ }
                }
                finally { CryptographicOperations.ZeroMemory(generated); }
            }
            var key = ReadKey();
            var plaintext = Encoding.UTF8.GetBytes(secret);
            try
            {
                var data = new byte[DataOffset + plaintext.Length];
                Header.CopyTo(data, 0);
                RandomNumberGenerator.Fill(data.AsSpan(4, NonceSize));
                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(data.AsSpan(4, NonceSize), plaintext, data.AsSpan(DataOffset),
                    data.AsSpan(4 + NonceSize, TagSize), Header);
                WritePrivateFile(ProfilePath, data, overwrite: true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    public void Delete()
    {
        lock (gate)
        {
            File.Delete(ProfilePath);
            // Keep the installation key so a concurrent app instance cannot lose it.
        }
    }

    private byte[] ReadKey()
    {
        if (!File.Exists(KeyPath))
            throw new InvalidOperationException("The saved sync settings key is missing. Set up sync again in Sync devices.");
        var key = File.ReadAllBytes(KeyPath);
        if (key.Length == 32) return key;
        CryptographicOperations.ZeroMemory(key);
        throw new CryptographicException("The saved sync settings key is damaged. Set up sync again in Sync devices.");
    }

    private static void WritePrivateFile(string path, byte[] data, bool overwrite)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
