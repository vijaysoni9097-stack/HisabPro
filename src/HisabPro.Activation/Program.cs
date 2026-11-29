using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using HisabPro.Activation;
using HisabPro.Infrastructure.Licensing;

// Operator commands run on the activation host. Website management additionally
// requires the server gateway secret and a real admin session.
if (args.FirstOrDefault() == "create-code-key" && args.Length == 2)
{
    var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
    if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    using var file = new FileStream(args[1], options);
    file.Write(RandomNumberGenerator.GetBytes(32));
    Console.WriteLine("Activation code key created. Back it up with the activation database.");
    return;
}

var database = Required("HISABPRO_ACTIVATION_DATABASE");
var codeKey = File.ReadAllBytes(Required("HISABPRO_ACTIVATION_CODE_KEY_FILE"));
var signingKey = File.ReadAllText(Required("HISABPRO_ACTIVATION_SIGNING_KEY_FILE"));
// Prevent a misconfigured host from consuming codes with an untrusted signing key.
var now = DateTime.UtcNow;
var selfTest = new LicensePayload("license", Guid.NewGuid().ToString("N"), "Signing key check", "self-test", now, now.AddDays(1));
if (!LicenseService.Validate(LicenseService.Serialize(LicenseService.Sign(selfTest, signingKey)), "self-test").IsSignatureValid)
    throw new InvalidOperationException("The server signing key does not match HisabPro's public verification key.");
var ledger = new ActivationLedger(database, codeKey, signingKey);
CryptographicOperations.ZeroMemory(codeKey);
var admins = new ActivationAdminStore(database);

if (args.FirstOrDefault() == "create-admin" && args.Length == 2)
{
    var password = ReadPassword("New admin password (at least 14 characters): ");
    var confirmation = ReadPassword("Confirm password: ");
    if (password != confirmation) throw new ArgumentException("The passwords do not match.");
    admins.SetPassword(args[1], password);
    Console.WriteLine("Admin account saved. Its previous sessions have been signed out.");
    return;
}

if (args.FirstOrDefault() == "issue" && args.Length is 5 or 6)
{
    var manifest = Path.GetFullPath(args[4]);
    if (File.Exists(manifest)) throw new IOException("The manifest already exists. Use a new destination for each customer.");
    var expiry = DateOnly.ParseExact(args[2], "yyyy-MM-dd", CultureInfo.InvariantCulture)
        .AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    var issued = ledger.Issue(args[1], expiry, args[3], args.Length == 6 ? int.Parse(args[5], CultureInfo.InvariantCulture) : 7);
    Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
    using (var file = new FileStream(manifest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        JsonSerializer.Serialize(file, issued.Offer, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
    Console.WriteLine($"Installer manifest: {manifest}");
    Console.WriteLine($"Activation reference: {issued.Offer.ActivationId}");
    Console.WriteLine($"Five-digit code (send separately to the customer): {issued.Code}");
    return;
}
if (args.FirstOrDefault() == "revoke" && args.Length == 2)
{
    Console.WriteLine(ledger.Revoke(args[1]) ? "Further activation and recovery using this code are disabled." : "Activation reference not found.");
    return;
}
if (args.Length != 0 && !args[0].StartsWith("--"))
    throw new ArgumentException("Commands: create-code-key <path>; create-admin <email>; issue <customer> <license-expiry-yyyy-MM-dd> <https-server-origin> <manifest.json> [valid-days]; revoke <activation-reference>. Run without a command to serve.");

var app = ActivationServer.Create(ledger, args, admins,
    Environment.GetEnvironmentVariable("HISABPRO_ACTIVATION_GATEWAY_TOKEN"),
    Environment.GetEnvironmentVariable("HISABPRO_ACTIVATION_PUBLIC_ORIGIN") ?? "https://www.engineersquare.in");
app.Run();

static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
    ? value : throw new InvalidOperationException($"Configure {name} before starting the activation service.");

static string ReadPassword(string prompt)
{
    Console.Write(prompt);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? throw new ArgumentException("No password was supplied.");
    var value = new System.Text.StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
        if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
        else if (!char.IsControl(key.KeyChar) && value.Length < 257) value.Append(key.KeyChar);
    }
}
