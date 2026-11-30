using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HisabPro.Infrastructure.Licensing;
using Microsoft.Data.Sqlite;

namespace HisabPro.Activation;

public sealed record IssuedActivation(ActivationOffer Offer, string Code);
public sealed record Redemption(int StatusCode, ActivationResponse Response);
public sealed record ActivationSummary(string ActivationId, string CustomerName, DateTime LicenseExpiresUtc,
    DateTime CodeExpiresUtc, string Status);

// One durable ledger is shared by the server and the operator's local issuance tool.
// BEGIN IMMEDIATE serializes competing claims, including claims from separate processes.
public sealed class ActivationLedger
{
    private readonly string connectionString;
    private readonly byte[] codeKey;
    private readonly string signingKey;
    private readonly Func<DateTime> clock;

    public ActivationLedger(string databasePath, byte[] codeKey, string signingKey, Func<DateTime>? clock = null)
    {
        if (codeKey.Length != 32) throw new ArgumentException("The activation code key must contain 32 bytes.");
        this.codeKey = codeKey.ToArray();
        this.signingKey = signingKey;
        this.clock = clock ?? (() => DateTime.UtcNow);
        var path = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.Write, Share = FileShare.ReadWrite };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (new FileStream(path, options)) { }
        connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, DefaultTimeout = 15 }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS Activations (
                ActivationId TEXT PRIMARY KEY,
                CodeHash BLOB NOT NULL UNIQUE,
                CustomerName TEXT NOT NULL,
                LicenseExpiresUtc TEXT NOT NULL,
                CodeExpiresUtc TEXT NOT NULL,
                DeviceId TEXT NULL,
                LicenseJson TEXT NULL,
                FailedAttempts INTEGER NOT NULL DEFAULT 0,
                BlockedUntilUtc TEXT NULL,
                Revoked INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS ActivationMetadata (Name TEXT PRIMARY KEY, Value BLOB NOT NULL);
            """;
        command.ExecuteNonQuery();
        using var fingerprint = connection.CreateCommand();
        fingerprint.CommandText = "INSERT OR IGNORE INTO ActivationMetadata VALUES ('CodeKeyFingerprint', $hash);";
        var expected = SHA256.HashData(this.codeKey);
        fingerprint.Parameters.AddWithValue("$hash", expected);
        fingerprint.ExecuteNonQuery();
        fingerprint.CommandText = "SELECT Value FROM ActivationMetadata WHERE Name='CodeKeyFingerprint';";
        if (fingerprint.ExecuteScalar() is not byte[] stored || !CryptographicOperations.FixedTimeEquals(expected, stored))
            throw new InvalidOperationException("This activation database uses a different code key. Restore its original key; do not reset the ledger.");
    }

    public IssuedActivation Issue(string customer, DateTime licenseExpiresUtc, string serverUrl, int validDays = 7,
        string activationPath = "/v1/activate")
    {
        var now = clock();
        if (string.IsNullOrWhiteSpace(customer) || customer.Trim().Length > 200 ||
            licenseExpiresUtc.Kind != DateTimeKind.Utc || licenseExpiresUtc <= now || validDays is < 1 or > 30)
            throw new ArgumentException("Supply a customer name, future UTC license expiry and 1–30 activation-validity days.");
        var offer = new ActivationOffer(Guid.NewGuid().ToString("N"), serverUrl, activationPath);
        offer.Validate();
        using var connection = Open();
        for (var attempt = 0; attempt < 128; attempt++)
        {
            var code = RandomNumberGenerator.GetInt32(10000, 100000).ToString(CultureInfo.InvariantCulture);
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO Activations
                (ActivationId, CodeHash, CustomerName, LicenseExpiresUtc, CodeExpiresUtc)
                VALUES ($id, $hash, $customer, $expiry, $codeExpiry);
                """;
            command.Parameters.AddWithValue("$id", offer.ActivationId);
            command.Parameters.AddWithValue("$hash", HashCode(code));
            command.Parameters.AddWithValue("$customer", customer.Trim());
            command.Parameters.AddWithValue("$expiry", Format(licenseExpiresUtc));
            command.Parameters.AddWithValue("$codeExpiry", Format(now.AddDays(validDays)));
            if (command.ExecuteNonQuery() == 1) return new(offer, code);
        }
        throw new InvalidOperationException("No unused five-digit code was allocated. Retry or contact support if the 90,000-code limit has been reached.");
    }

    public Redemption Redeem(ActivationRequest request)
    {
        if (!request.IsValid) return Failure(400, "Invalid activation details.");
        var now = clock();
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = "SELECT * FROM Activations WHERE ActivationId=$id;";
        read.Parameters.AddWithValue("$id", request.ActivationId);
        using var reader = read.ExecuteReader();
        if (!reader.Read()) return Failure(403, "The activation code is incorrect or does not match this installer.");
        var hash = (byte[])reader["CodeHash"];
        var customer = (string)reader["CustomerName"];
        var expires = Parse((string)reader["LicenseExpiresUtc"]);
        var codeExpires = Parse((string)reader["CodeExpiresUtc"]);
        var device = reader["DeviceId"] as string;
        var licenseJson = reader["LicenseJson"] as string;
        var failures = Convert.ToInt32(reader["FailedAttempts"]);
        var blockedUntil = reader["BlockedUntilUtc"] is string blocked ? Parse(blocked) : DateTime.MinValue;
        var revoked = Convert.ToInt32(reader["Revoked"]) != 0;
        reader.Close();
        if (revoked || failures >= 20 || now >= expires || (device is null && now >= codeExpires))
            return Failure(410, "This activation is expired or disabled. Contact HisabPro support.");
        if (now < blockedUntil) return Failure(429, "Too many attempts. Wait 15 minutes before retrying.");
        if (!CryptographicOperations.FixedTimeEquals(hash, HashCode(request.Code)))
        {
            failures++;
            using var deny = connection.CreateCommand();
            deny.Transaction = transaction;
            deny.CommandText = "UPDATE Activations SET FailedAttempts=$failures, BlockedUntilUtc=$until WHERE ActivationId=$id;";
            deny.Parameters.AddWithValue("$failures", failures);
            deny.Parameters.AddWithValue("$until", failures % 5 == 0 ? Format(now.AddMinutes(15)) : DBNull.Value);
            deny.Parameters.AddWithValue("$id", request.ActivationId);
            deny.ExecuteNonQuery();
            transaction.Commit();
            return Failure(failures >= 20 ? 410 : failures % 5 == 0 ? 429 : 403, "The activation code is incorrect or temporarily blocked.");
        }
        if (device is not null && !string.Equals(device, request.DeviceId, StringComparison.Ordinal))
            return Failure(409, "This code has already been used on another computer.");

        // Retries on the original computer are idempotent. A Windows reinstall
        // with a different device identity needs a new code from the operator.
        if (licenseJson is not null)
        {
            var previous = System.Text.Json.JsonSerializer.Deserialize<SignedLicense>(licenseJson,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            if (previous.Payload.InstallationId == request.InstallationId)
                return new(200, new(licenseJson, "This computer is activated."));
        }
        var payload = new LicensePayload("license", request.ActivationId, customer, request.InstallationId,
            now, expires, DeviceId: request.DeviceId);
        // Sign before consuming the code. A signing failure rolls the transaction back.
        var signed = LicenseService.Serialize(LicenseService.Sign(payload, signingKey));
        using var claim = connection.CreateCommand();
        claim.Transaction = transaction;
        claim.CommandText = """
            UPDATE Activations SET DeviceId=$device, LicenseJson=$license, FailedAttempts=0, BlockedUntilUtc=NULL
            WHERE ActivationId=$id;
            """;
        claim.Parameters.AddWithValue("$device", request.DeviceId);
        claim.Parameters.AddWithValue("$license", signed);
        claim.Parameters.AddWithValue("$id", request.ActivationId);
        claim.ExecuteNonQuery();
        transaction.Commit();
        return new(200, new(signed, "This computer is activated. You can use HisabPro offline."));
    }

    public bool Revoke(string activationId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Activations SET Revoked=1 WHERE ActivationId=$id;";
        command.Parameters.AddWithValue("$id", activationId);
        return command.ExecuteNonQuery() == 1;
    }

    public IReadOnlyList<ActivationSummary> ListRecent()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ActivationId, CustomerName, LicenseExpiresUtc, CodeExpiresUtc, DeviceId, Revoked, FailedAttempts, BlockedUntilUtc
            FROM Activations ORDER BY rowid DESC LIMIT 100;
            """;
        using var reader = command.ExecuteReader();
        var rows = new List<ActivationSummary>();
        var now = clock();
        while (reader.Read())
        {
            var expires = Parse(reader.GetString(2));
            var codeExpires = Parse(reader.GetString(3));
            var used = !reader.IsDBNull(4);
            var status = reader.GetInt32(5) != 0 ? "revoked" : reader.GetInt32(6) >= 20 ? "disabled" :
                now >= expires || (!used && now >= codeExpires) ? "expired" :
                !reader.IsDBNull(7) && now < Parse(reader.GetString(7)) ? "blocked" : used ? "activated" : "unused";
            rows.Add(new(reader.GetString(0), reader.GetString(1), expires, codeExpires, status));
        }
        return rows;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private byte[] HashCode(string code) => HMACSHA256.HashData(codeKey, Encoding.UTF8.GetBytes(code));
    private static string Format(DateTime value) => value.ToString("O", CultureInfo.InvariantCulture);
    private static DateTime Parse(string value) => DateTime.ParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static Redemption Failure(int status, string message) => new(status, new(null, message));
}
