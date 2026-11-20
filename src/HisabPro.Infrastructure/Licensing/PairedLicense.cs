using System.Text.Json;
using System.Security.Cryptography;
using HisabPro.Sync;

namespace HisabPro.Infrastructure.Licensing;

// This is the original issuer-signed license, not a license signed by the host.
public sealed record PairedLicenseProof(Guid HostId, string InstallationId, string SignedLicenseJson);

public static class PairedLicense
{
    public const string Operation = "license/1";

    public static LicenseValidation Validate(PairedLicenseProof? proof, Guid expectedHostId,
        DateTime? nowUtc = null, string? verificationKeyPem = null)
    {
        if (proof is null || expectedHostId == Guid.Empty || proof.HostId != expectedHostId ||
            string.IsNullOrWhiteSpace(proof.InstallationId) || string.IsNullOrWhiteSpace(proof.SignedLicenseJson))
            return Invalid("Connect to your licensed desktop to verify its license.");

        LicenseValidation result;
        try { result = LicenseService.Validate(proof.SignedLicenseJson, proof.InstallationId, nowUtc, verificationKeyPem); }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException or JsonException)
        { return Invalid("The desktop's signed license could not be verified."); }
        if (!result.IsSignatureValid || result.Payload?.Kind != "license")
            return Invalid("The desktop's signed license could not be verified. Activate the desktop before pairing.");

        return result with
        {
            Message = result.IsExpired
                ? "Your desktop license has expired. Renew it on the desktop, then reconnect this device."
                : $"Using the desktop license for {result.Payload.CustomerName}. {result.Message}"
        };
    }

    public static async Task<PairedLicenseProof> FetchAsync(RelayConnection connection, Guid expectedHostId,
        Func<PairedLicenseProof?, Guid, LicenseValidation>? verify = null, CancellationToken token = default)
    {
        try
        {
            var json = await connection.CallAsync(connection.RemotePeer, Operation, new { }, token).ConfigureAwait(false);
            var proof = JsonSerializer.Deserialize<PairedLicenseProof>(json);
            var validation = (verify ?? ((proof, host) => Validate(proof, host)))(proof, expectedHostId);
            if (!validation.IsSignatureValid)
                throw new InvalidOperationException(validation.Message);
            return proof!;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            throw new InvalidOperationException("Could not verify the desktop license. Update HisabPro on the desktop and sign in there. " + connection.ConnectionHelp, exception);
        }
    }

    private static LicenseValidation Invalid(string message) => new(false, false, 0, message, null);
}
