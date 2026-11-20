using System.Security.Cryptography;
using System.Text.Json;

namespace HisabPro.Sync;

public sealed class RelayConfigurationException(string message) : FormatException(message);

// Never send EncryptionKey to the relay. The relay sees only a separate room capability.
public sealed record PairingInvitation(int Version, string RelayUrl, string RoomCapability,
    string EncryptionKey, Guid HostId, string Transport = "relay", string? CertificateSha256 = null)
{
    public bool IsLocalWifi => Transport == "local-wifi";
    public static PairingInvitation Create(string relayUrl)
    {
        ValidateEndpoint(relayUrl);
        return new(1, relayUrl, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), Guid.NewGuid());
    }
    public static PairingInvitation CreateLocal(string endpoint, string certificateSha256)
    {
        var value = new PairingInvitation(2, endpoint, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), Guid.NewGuid(), "local-wifi", certificateSha256);
        value.ValidateTransport();
        return value;
    }
    public void ValidateTransport()
    {
        ValidateEndpoint(RelayUrl);
        if (!IsLocalWifi)
        {
            if (Transport != "relay" || Version != 1 || CertificateSha256 is not null) throw new FormatException("Unsupported pairing connection type.");
            return;
        }
        var endpoint = new Uri(RelayUrl);
        if (Version != 2 || endpoint.Scheme != "wss" || !LocalNetworkAddress.IsPrivateAddress(endpoint.Host) ||
            CertificateSha256?.Length != 64 || Convert.FromHexString(CertificateSha256).Length != 32)
            throw new FormatException("Local Wi-Fi pairing requires a private network address and the desktop's certificate fingerprint.");
    }
    public string Encode() => "hisabpro:pair:" + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));
    public static PairingInvitation Parse(string text)
    {
        try
        {
            const string prefix = "hisabpro:pair:";
            if (text.Length > 4096 || !text.Trim().StartsWith(prefix, StringComparison.Ordinal)) throw new FormatException();
            var value = JsonSerializer.Deserialize<PairingInvitation>(Convert.FromBase64String(text.Trim()[prefix.Length..]))
                ?? throw new FormatException();
            value.ValidateTransport();
            if (value.HostId == Guid.Empty ||
                value.RoomCapability.Length != 64 || Convert.FromHexString(value.RoomCapability).Length != 32 ||
                Convert.FromBase64String(value.EncryptionKey).Length != 32) throw new FormatException();
            return value;
        }
        catch (Exception ex) when (ex is not RelayConfigurationException && (ex is FormatException or JsonException or ArgumentException or NullReferenceException))
        { throw new FormatException("This pairing key is invalid or uses an unsupported version."); }
    }
    public static void ValidateEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "wss" && !(uri.Scheme == "ws" && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new FormatException("Enter a secure relay address starting with wss:// (ws:// is allowed only for localhost testing).");
        var host = uri.IdnHost.TrimEnd('.');
        if (host.Equals("your-relay-address", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("yourdomain.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".yourdomain.com", StringComparison.OrdinalIgnoreCase) ||
            new[] { "example.com", "example.net", "example.org", "invalid" }.Any(example =>
                host.Equals(example, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + example, StringComparison.OrdinalIgnoreCase)))
            throw new RelayConfigurationException("This is an example internet relay address. Choose Local Wi-Fi pairing on the desktop, or enter the address of a running hosted relay.");
    }
    public string RoomId => Convert.ToHexString(SHA256.HashData(Convert.FromHexString(RoomCapability)));
}
