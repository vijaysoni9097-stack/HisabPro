using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HisabPro.Sync;

public sealed record RelayFrame(Guid Sender, Guid Recipient, string Payload);
public sealed class EncryptedFrames(PairingInvitation invitation)
{
    public const int MaxFrameBytes = 2 * 1024 * 1024;
    private readonly byte[] key = Convert.FromBase64String(invitation.EncryptionKey);
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    public RelayFrame Seal<T>(Guid sender, Guid recipient, T value)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(value);
        if (plain.Length > MaxFrameBytes / 2) throw new InvalidOperationException("This result is too large to sync in one request.");
        var bytes = new byte[12 + 16 + plain.Length];
        RandomNumberGenerator.Fill(bytes.AsSpan(0, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(bytes.AsSpan(0, 12), plain, bytes.AsSpan(28), bytes.AsSpan(12, 16), Associated(sender, recipient));
        return new(sender, recipient, Convert.ToBase64String(bytes));
    }
    public T Open<T>(RelayFrame frame)
    {
        var bytes = Convert.FromBase64String(frame.Payload);
        if (bytes.Length < 28 || bytes.Length > MaxFrameBytes) throw new CryptographicException("Invalid encrypted message.");
        var nonce = frame.Sender + ":" + Convert.ToHexString(bytes.AsSpan(0, 12));
        var plain = new byte[bytes.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(bytes.AsSpan(0, 12), bytes.AsSpan(28), bytes.AsSpan(12, 16), plain, Associated(frame.Sender, frame.Recipient));
        // Do not discard old nonces: a new connection identity is required at the limit.
        lock (seen)
            if (seen.Count >= 100_000 || !seen.Add(nonce)) throw new CryptographicException("Replayed message or session limit reached. Reconnect.");
        return JsonSerializer.Deserialize<T>(plain) ?? throw new CryptographicException("Invalid encrypted message.");
    }
    private byte[] Associated(Guid sender, Guid recipient) => Encoding.UTF8.GetBytes($"HisabPro/1/{invitation.RoomId}/{sender}/{recipient}");
}
