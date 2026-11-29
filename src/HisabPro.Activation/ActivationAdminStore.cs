using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace HisabPro.Activation;

public sealed record AdminSession(string Token, string UserName, DateTime ExpiresAtUtc);
public sealed record AdminIdentity(string UserName, DateTime ExpiresAtUtc);

public sealed class ActivationAdminStore
{
    private const int Iterations = 310_000;
    private readonly string connectionString;
    private readonly Func<DateTime> clock;

    public ActivationAdminStore(string databasePath, Func<DateTime>? clock = null)
    {
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(databasePath), Pooling = false, DefaultTimeout = 15 }.ToString();
        this.clock = clock ?? (() => DateTime.UtcNow);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS ActivationAdmins (UserName TEXT PRIMARY KEY, Salt BLOB NOT NULL, PasswordHash BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS ActivationAdminSessions (TokenHash TEXT PRIMARY KEY, UserName TEXT NOT NULL, ExpiresUtc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS ActivationAdminLoginGuard (Id INTEGER PRIMARY KEY CHECK(Id=1), Failures INTEGER NOT NULL, BlockedUntilUtc INTEGER NOT NULL);
            INSERT OR IGNORE INTO ActivationAdminLoginGuard VALUES (1, 0, 0);
            """;
        command.ExecuteNonQuery();
    }

    public void SetPassword(string userName, string password)
    {
        userName = Normalize(userName);
        if (userName.Length is < 3 or > 200 || !userName.Contains('@') || password.Length is < 14 or > 256)
            throw new ArgumentException("Use an admin email and a unique password of 14–256 characters.");
        var salt = RandomNumberGenerator.GetBytes(32);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ActivationAdmins VALUES ($user, $salt, $hash)
            ON CONFLICT(UserName) DO UPDATE SET Salt=$salt, PasswordHash=$hash;
            DELETE FROM ActivationAdminSessions WHERE UserName=$user;
            UPDATE ActivationAdminLoginGuard SET Failures=0, BlockedUntilUtc=0 WHERE Id=1;
            """;
        command.Parameters.AddWithValue("$user", userName);
        command.Parameters.AddWithValue("$salt", salt);
        command.Parameters.AddWithValue("$hash", hash);
        command.ExecuteNonQuery();
        transaction.Commit();
        CryptographicOperations.ZeroMemory(hash);
    }

    public (AdminSession? Session, bool Blocked) Login(string? userName, string? password)
    {
        if (userName is null || password is null || userName.Length > 200 || password.Length > 256)
            return (null, false);
        var now = clock();
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Failures, BlockedUntilUtc FROM ActivationAdminLoginGuard WHERE Id=1;";
        using var guard = command.ExecuteReader();
        guard.Read();
        var failures = guard.GetInt32(0);
        var blockedUntil = guard.GetInt64(1);
        guard.Close();
        if (blockedUntil > now.Ticks) return (null, true);
        if (blockedUntil != 0) failures = 0;
        command.CommandText = "SELECT Salt, PasswordHash FROM ActivationAdmins WHERE UserName=$user;";
        command.Parameters.AddWithValue("$user", Normalize(userName));
        using var account = command.ExecuteReader();
        var found = account.Read();
        var salt = found ? (byte[])account[0] : new byte[32];
        var expected = found ? (byte[])account[1] : new byte[32];
        account.Close();
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var valid = CryptographicOperations.FixedTimeEquals(expected, actual) && found;
        CryptographicOperations.ZeroMemory(actual);
        if (!valid)
        {
            failures++;
            command.CommandText = "UPDATE ActivationAdminLoginGuard SET Failures=$failures, BlockedUntilUtc=$until WHERE Id=1;";
            command.Parameters.AddWithValue("$failures", failures);
            command.Parameters.AddWithValue("$until", failures >= 5 ? now.AddMinutes(15).Ticks : 0);
            command.ExecuteNonQuery();
            transaction.Commit();
            return (null, failures >= 5);
        }
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var expires = now.AddHours(8);
        command.CommandText = """
            UPDATE ActivationAdminLoginGuard SET Failures=0, BlockedUntilUtc=0 WHERE Id=1;
            DELETE FROM ActivationAdminSessions WHERE ExpiresUtc <= $now;
            INSERT INTO ActivationAdminSessions VALUES ($token, $user, $expires);
            """;
        command.Parameters.AddWithValue("$now", now.Ticks);
        command.Parameters.AddWithValue("$token", HashToken(token));
        command.Parameters.AddWithValue("$expires", expires.Ticks);
        command.ExecuteNonQuery();
        transaction.Commit();
        return (new(token, Normalize(userName), expires), false);
    }

    public AdminIdentity? GetSession(string? token)
    {
        if (token is not { Length: 64 } || !token.All(Uri.IsHexDigit)) return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserName, ExpiresUtc FROM ActivationAdminSessions WHERE TokenHash=$token AND ExpiresUtc > $now;";
        command.Parameters.AddWithValue("$token", HashToken(token));
        command.Parameters.AddWithValue("$now", clock().Ticks);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), new DateTime(reader.GetInt64(1), DateTimeKind.Utc)) : null;
    }

    public void Logout(string? token)
    {
        if (token is not { Length: 64 }) return;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ActivationAdminSessions WHERE TokenHash=$token;";
        command.Parameters.AddWithValue("$token", HashToken(token));
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }
    private static string Normalize(string value) => value.Trim().ToLowerInvariant();
    private static string HashToken(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
