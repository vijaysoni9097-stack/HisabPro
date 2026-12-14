using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace HisabPro.Sync;

// No ASP.NET hosting dependency: the desktop owns a small, certificate-pinned TLS endpoint.
// The certificate's private key is stored only in the host's OS-protected sync profile.
public sealed class LocalPairingServer : IAsyncDisposable
{
    // Schannel cannot use an ephemeral imported private key for server TLS.
    // UserKeySet keeps its temporary key container scoped to the Windows user;
    // disposing the certificate releases it. Certificate pinning is unchanged.
    private static X509KeyStorageFlags CertificateStorageFlags => OperatingSystem.IsWindows()
        ? X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable
        : OperatingSystem.IsMacOS()
            ? X509KeyStorageFlags.Exportable
            : X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable;
    private readonly TcpListener listener;
    private readonly X509Certificate2 certificate;
    private readonly LocalPairingRoom room = new();
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim slots = new(12, 12);
    private readonly ConcurrentDictionary<Guid, Task> connections = new();
    private PairingInvitation? invitation;
    private Task? accepting;
    private int disposed;
    public string Endpoint { get; }
    public string CertificateSha256 => Convert.ToHexString(SHA256.HashData(certificate.RawData));
    public string CertificatePfx => Convert.ToBase64String(certificate.Export(X509ContentType.Pfx));

    public LocalPairingServer(IPAddress address, int port = 0, string? certificatePfx = null)
    {
        if (!LocalNetworkAddress.IsPrivateAddress(address)) throw new ArgumentException("Use a local network address.", nameof(address));
        certificate = certificatePfx is null ? CreateCertificate(address) : X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(certificatePfx), null, CertificateStorageFlags);
        try
        {
            if (!certificate.HasPrivateKey || DateTime.UtcNow >= certificate.NotAfter.ToUniversalTime())
                throw new InvalidOperationException("Local pairing's security certificate has expired. Start local pairing again and scan the new QR.");
            listener = new TcpListener(address, port);
            listener.Start(12);
            Endpoint = $"wss://{address}:{((IPEndPoint)listener.LocalEndpoint).Port}/relay";
        }
        catch (SocketException exception)
        {
            certificate.Dispose();
            throw new IOException("Could not start local pairing on the desktop. Close any other copy of HisabERP using this address and allow local network access through the firewall.", exception);
        }
        catch { certificate.Dispose(); throw; }
    }
    public void Start(PairingInvitation pairing)
    {
        pairing.ValidateTransport();
        if (!pairing.IsLocalWifi || pairing.RelayUrl != Endpoint || pairing.CertificateSha256 != CertificateSha256)
            throw new ArgumentException("The local invitation does not match this desktop server.", nameof(pairing));
        if (accepting is not null) throw new InvalidOperationException("Local pairing is already running.");
        invitation = pairing;
        accepting = AcceptAsync();
    }
    private static X509Certificate2 CreateCertificate(IPAddress address)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=HisabPro Local Wi-Fi", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var names = new SubjectAlternativeNameBuilder(); names.AddIpAddress(address); names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(3));
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, CertificateStorageFlags);
    }
    private async Task AcceptAsync()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stopping.Token).ConfigureAwait(false);
                if (!slots.Wait(0)) { client.Dispose(); continue; }
                var id = Guid.NewGuid();
                var task = HandleAsync(client);
                connections[id] = task;
                _ = task.ContinueWith(_ => connections.TryRemove(id, out var removed), TaskScheduler.Default);
            }
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException) { }
    }
    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using (client)
            await using (var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false))
            {
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                handshake.CancelAfter(TimeSpan.FromSeconds(8));
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false
                }, handshake.Token).ConfigureAwait(false);
                var header = await ReadHeaderAsync(tls, handshake.Token).ConfigureAwait(false);
                var lines = header.Split("\r\n", StringSplitOptions.None);
                var request = lines[0].Split(' ');
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines.Skip(1).Where(line => line.Length != 0))
                {
                    var colon = line.IndexOf(':');
                    if (colon < 1 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim())) throw new IOException("Invalid handshake.");
                }
                var path = request.Length == 3 ? request[1].Split('/', StringSplitOptions.RemoveEmptyEntries) : [];
                var allowed = request.Length == 3 && request[0] == "GET" && request[2] == "HTTP/1.1" &&
                    path.Length == 3 && path[0] == "relay" && path[1] == invitation!.RoomId && Guid.TryParse(path[2], out var parsed) && parsed != Guid.Empty &&
                    headers.GetValueOrDefault("Upgrade")?.Equals("websocket", StringComparison.OrdinalIgnoreCase) == true &&
                    headers.GetValueOrDefault("Connection")?.Split(',').Any(value => value.Trim().Equals("upgrade", StringComparison.OrdinalIgnoreCase)) == true &&
                    headers.GetValueOrDefault("Sec-WebSocket-Version") == "13" && !headers.ContainsKey("Origin") &&
                    !headers.ContainsKey("Transfer-Encoding") && (!headers.TryGetValue("Content-Length", out var length) || length == "0") &&
                    Authorize(headers.GetValueOrDefault("Authorization"));
                if (!allowed || !headers.TryGetValue("Sec-WebSocket-Key", out var websocketKey) || Convert.FromBase64String(websocketKey).Length != 16)
                {
                    await tls.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), handshake.Token).ConfigureAwait(false);
                    return;
                }
                var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(websocketKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                await tls.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"), handshake.Token).ConfigureAwait(false);
                await tls.FlushAsync(handshake.Token).ConfigureAwait(false);
                using var websocket = WebSocket.CreateFromStream(tls, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.FromSeconds(20));
                await room.RunAsync(Guid.Parse(path[2]), headers.GetValueOrDefault("X-HisabPro-Host") == "1", websocket, stopping.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or AuthenticationException or OperationCanceledException or SocketException or FormatException or WebSocketException) { }
        finally { slots.Release(); }
    }
    private bool Authorize(string? value)
    {
        if (value is null || value.Length != 71 || !value.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(value[7..]), Convert.FromHexString(invitation!.RoomCapability)); }
        catch (FormatException) { return false; }
    }
    private static async Task<string> ReadHeaderAsync(Stream stream, CancellationToken token)
    {
        using var header = new MemoryStream(); var one = new byte[1]; var matched = 0;
        while (header.Length < 16384)
        {
            if (await stream.ReadAsync(one, token).ConfigureAwait(false) != 1) throw new IOException("Incomplete handshake.");
            header.WriteByte(one[0]);
            matched = one[0] == "\r\n\r\n"[matched] ? matched + 1 : one[0] == '\r' ? 1 : 0;
            if (matched == 4) return Encoding.ASCII.GetString(header.ToArray());
        }
        throw new IOException("Handshake too large.");
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stopping.Cancel(); listener.Stop(); room.Dispose();
        if (accepting is not null) await accepting.ConfigureAwait(false);
        await Task.WhenAll(connections.Values).ConfigureAwait(false);
        certificate.Dispose(); stopping.Dispose(); slots.Dispose();
    }
}
