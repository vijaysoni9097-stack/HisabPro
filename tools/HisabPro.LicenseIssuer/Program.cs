using System.Globalization;
using System.Security.Cryptography;
using HisabPro.Infrastructure.Licensing;

if (args.Length == 0)
{
    PrintUsage();
    return 2;
}

try
{
    switch (args[0])
    {
        case "issue" when args.Length == 6:
        {
            var expiresOn = DateOnly.ParseExact(args[4], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (expiresOn < DateOnly.FromDateTime(DateTime.UtcNow))
            {
                throw new ArgumentException("The license expiry date must be today or a future UTC date.");
            }
            var payload = new LicensePayload(
                "license",
                Guid.NewGuid().ToString("N"),
                args[3],
                args[2],
                DateTime.UtcNow,
                expiresOn.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            await WriteSignedFileAsync(args[1], args[5], payload);
            Console.WriteLine($"Issued {payload.LicenseId} for {payload.CustomerName}, valid through {expiresOn:yyyy-MM-dd} UTC.");
            return 0;
        }
        case "recover" when args.Length == 5:
        {
            var payload = new LicensePayload(
                "owner-reset",
                Guid.NewGuid().ToString("N"),
                args[3],
                args[2],
                DateTime.UtcNow,
                DateTime.UtcNow.AddDays(7));
            await WriteSignedFileAsync(args[1], args[4], payload);
            Console.WriteLine($"Issued a one-time owner recovery file for {payload.CustomerName}; it expires in 7 days.");
            return 0;
        }
        default:
            PrintUsage();
            return 2;
    }
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                  FormatException or ArgumentException or CryptographicException)
{
    Console.Error.WriteLine($"License operation failed: {exception.Message}");
    return 1;
}

static async Task WriteSignedFileAsync(string privateKeyPath, string destinationPath, LicensePayload payload)
{
    if (!File.Exists(privateKeyPath))
    {
        throw new FileNotFoundException("The private signing key could not be found.", privateKeyPath);
    }

    var privateKey = await File.ReadAllTextAsync(privateKeyPath);
    var signedLicense = LicenseService.Sign(payload, privateKey);
    var fullPath = Path.GetFullPath(destinationPath);
    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
    await File.WriteAllTextAsync(fullPath, LicenseService.Serialize(signedLicense));
    Console.WriteLine($"Signed file created: {fullPath}");
}

static void PrintUsage()
{
    Console.WriteLine("HisabPro developer license issuer");
    Console.WriteLine("  issue   <private-key.pem> <installation-id> <customer-name> <expiry-yyyy-MM-dd> <license-file>");
    Console.WriteLine("  recover <private-key.pem> <installation-id> <customer-name> <recovery-file>");
}
