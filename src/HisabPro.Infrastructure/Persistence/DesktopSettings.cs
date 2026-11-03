using System.Security.Cryptography;
using System.Text.Json;

namespace HisabPro.Infrastructure.Persistence;

public sealed class DesktopSettings
{
    public string InstallationId { get; set; } = string.Empty;
    public string BackupDirectory { get; set; } = string.Empty;
    public int BackupIntervalDays { get; set; } = 1;
    public int BackupRetentionCount { get; set; } = 30;
    public DateTime? LastAutomaticBackupUtc { get; set; }
    public bool HasCompletedInitialImport { get; set; }
    public List<string> ConsumedRecoveryIds { get; set; } = [];
}

public static class DesktopSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static string SettingsPath => Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "desktop-settings.json");

    public static DesktopSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return new DesktopSettings();
        }

        return JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(SettingsPath))
               ?? throw new InvalidDataException("HisabPro desktop settings could not be read.");
    }

    public static void Save(DesktopSettings settings)
    {
        var path = SettingsPath;
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temporaryPath, path, overwrite: true);
    }
}

public sealed class LocalOwnerCredentials
{
    public string Username { get; set; } = string.Empty;
    public string Salt { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
}

public static class LocalOwnerCredentialStore
{
    private const int Iterations = 310_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static string CredentialsPath => Path.Combine(LocalDatabase.GetApplicationDataDirectory(), "owner-credentials.json");

    public static bool Exists => HasCredentials(CredentialsPath);

    public static bool HasCredentials(string path) => File.Exists(path);

    public static LocalOwnerCredentials? Load(string? path = null)
    {
        path ??= CredentialsPath;
        return HasCredentials(path)
            ? JsonSerializer.Deserialize<LocalOwnerCredentials>(File.ReadAllText(path))
              ?? throw new InvalidDataException("HisabPro owner credentials could not be read.")
            : null;
    }

    public static void Save(string username, string password, string? credentialsPath = null)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var record = new LocalOwnerCredentials
        {
            Username = username,
            Salt = Convert.ToBase64String(salt),
            PasswordHash = Convert.ToBase64String(hash)
        };
        var path = credentialsPath ?? CredentialsPath;
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(record, JsonOptions));
        File.Move(temporaryPath, path, overwrite: true);
    }

    public static bool Verify(string username, string password, string? credentialsPath = null)
    {
        var credentials = Load(credentialsPath);
        if (credentials is null || !string.Equals(credentials.Username, username, StringComparison.Ordinal))
        {
            return false;
        }

        var salt = Convert.FromBase64String(credentials.Salt);
        var expectedHash = Convert.FromBase64String(credentials.PasswordHash);
        var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
}
