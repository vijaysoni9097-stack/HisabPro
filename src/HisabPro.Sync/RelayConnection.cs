using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace HisabPro.Sync;

public sealed class RelayUnavailableException(string endpoint, Exception inner)
    : IOException($"The relay service at {endpoint} could not be reached. Check that a real relay is hosted at this address. A sample address will not work.", inner);

public sealed record RpcMessage(Guid Id, bool Reply, string Operation, string Body, string? Error = null);
public sealed class RelayConnection : IAsyncDisposable
{
    private readonly ClientWebSocket socket = new();
    private readonly SemaphoreSlim sending = new(1, 1);
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<RpcMessage>> pending = new();
    private readonly EncryptedFrames encryption;
    private readonly PairingInvitation invitation;
    private Task? receiving;
    private int disposed;
    private readonly SemaphoreSlim workers = new(16, 16);
    private readonly ConcurrentDictionary<Guid, Task> requests = new();
    private TaskCompletionSource<Guid> hostReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Guid DeviceId { get; } = Guid.NewGuid();
    public bool IsConnected => socket.State == WebSocketState.Open;
    public bool IsLocalWifi => invitation.IsLocalWifi;
    public string ConnectionHelp => IsLocalWifi
        ? "Connect both devices to the same Wi-Fi and keep HisabPro signed in and open on the desktop."
        : "Connect both devices to the internet and keep the host app signed in and open.";
    public Func<Guid, RpcMessage, Task<string>>? HandleRequest { get; set; }
    public event Action? Disconnected;
    public event Action<Guid>? PeerLeft;
    public event Action<Guid>? HostChanged;
    public bool IsHost { get; init; }
    public RelayConnection(PairingInvitation invitation) { this.invitation = invitation; encryption = new(invitation); }
    public async Task ConnectAsync(CancellationToken token = default)
    {
        invitation.ValidateTransport();
        var builder = new UriBuilder(invitation.RelayUrl);
        builder.Path = builder.Path.TrimEnd('/') + $"/{invitation.RoomId}/{DeviceId}";
        socket.Options.SetRequestHeader("Authorization", "Bearer " + invitation.RoomCapability);
        if (IsHost) socket.Options.SetRequestHeader("X-HisabPro-Host", "1");
        var rejectedCertificate = false;
        if (invitation.IsLocalWifi)
        {
            var expectedCertificate = Convert.FromHexString(invitation.CertificateSha256!);
            socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            {
                var valid = certificate is X509Certificate2 cert && DateTime.UtcNow >= cert.NotBefore.ToUniversalTime() &&
                    DateTime.UtcNow < cert.NotAfter.ToUniversalTime() && CryptographicOperations.FixedTimeEquals(
                        SHA256.HashData(cert.RawData), expectedCertificate);
                rejectedCertificate = !valid;
                return valid;
            };
        }
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
        try { await socket.ConnectAsync(builder.Uri, token).ConfigureAwait(false); }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
        {
            if (rejectedCertificate) throw new IOException("The desktop's security identity does not match this pairing key. Scan the latest QR directly from your desktop.", exception);
            if (invitation.IsLocalWifi) throw new IOException("Cannot reach your desktop on the local network. Connect both devices to the same Wi-Fi, keep HisabPro open on the desktop, and allow it through the desktop firewall. If its network address changed, scan the new QR.", exception);
            throw new RelayUnavailableException(invitation.RelayUrl, exception);
        }
        receiving = ReceiveAsync();
    }
    public async Task<string> CallAsync(Guid recipient, string operation, object body, CancellationToken token = default)
    {
        if (!IsConnected) throw new IOException(ConnectionHelp);
        if (pending.Count >= 64) throw new IOException("Too many sync requests. Please wait.");
        var request = new RpcMessage(Guid.NewGuid(), false, operation, JsonSerializer.Serialize(body));
        var completion = new TaskCompletionSource<RpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[request.Id] = completion;
        try
        {
            await SendAsync(recipient, request, token).ConfigureAwait(false);
            var reply = await completion.Task.WaitAsync(TimeSpan.FromSeconds(45), token).ConfigureAwait(false);
            if (reply.Error is not null) throw new IOException(reply.Error);
            return reply.Body;
        }
        catch (TimeoutException)
        { throw new IOException("The host did not respond. " + ConnectionHelp + " If saving, check history before trying again."); }
        finally { pending.TryRemove(request.Id, out _); }
    }
    private async Task SendAsync(Guid recipient, RpcMessage message, CancellationToken token)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(encryption.Seal(DeviceId, recipient, message));
        await sending.WaitAsync(token).ConfigureAwait(false);
        try { await socket.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, token).ConfigureAwait(false); }
        finally { sending.Release(); }
    }
    private async Task ReceiveAsync()
    {
        try
        {
            while (!stopping.IsCancellationRequested && IsConnected)
            {
                var bytes = await ReceiveFrameAsync(socket, stopping.Token).ConfigureAwait(false);
                if (bytes is null) break;
                using (var document = JsonDocument.Parse(bytes))
                {
                    if (document.RootElement.TryGetProperty("Host", out var host))
                    {
                        var id = host.GetGuid();
                        if (RemotePeer != id)
                        {
                            RemotePeer = id;
                            if (id == Guid.Empty) hostReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            else hostReady.TrySetResult(id);
                            HostChanged?.Invoke(id);
                        }
                        continue;
                    }
                    if (document.RootElement.TryGetProperty("PeerLeft", out var left)) { PeerLeft?.Invoke(left.GetGuid()); continue; }
                }
                var frame = JsonSerializer.Deserialize<RelayFrame>(bytes) ?? throw new IOException("Invalid relay frame.");
                if (frame.Recipient != DeviceId) throw new IOException("Invalid relay recipient.");
                var message = encryption.Open<RpcMessage>(frame);
                if (message.Reply)
                {
                    // Only the intended host may answer a pending request.
                    if (frame.Sender == RemotePeer && pending.TryGetValue(message.Id, out var completion)) completion.TrySetResult(message);
                }
                else if (HandleRequest is not null)
                {
                    if (!workers.Wait(0)) throw new IOException("Too many concurrent sync requests.");
                    var work = Task.Run(async () =>
                    {
                        try
                        {
                            string? error = null; string result = "null";
                            try { result = await HandleRequest(frame.Sender, message).ConfigureAwait(false); }
                            catch { error = "The host could not complete this request. Reconnect and check history before saving again."; }
                            await SendAsync(frame.Sender, new(message.Id, true, message.Operation, result, error), stopping.Token).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException) { }
                        finally { workers.Release(); }
                    });
                    requests[message.Id] = work;
                    _ = work.ContinueWith(_ => { requests.TryRemove(message.Id, out var removed); }, TaskScheduler.Default);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or System.Security.Cryptography.CryptographicException or JsonException or OperationCanceledException or FormatException) { }
        finally
        {
            socket.Abort();
            foreach (var item in pending.Values) item.TrySetException(new IOException("Sync disconnected. Reconnect and check history before retrying a save."));
            Disconnected?.Invoke();
        }
    }
    // The authenticated host session is discovered by an encrypted hello, never a fixed routing ID.
    public Guid RemotePeer { get; set; }
    public async Task WaitForHostAsync(CancellationToken token = default)
    {
        try { await hostReady.Task.WaitAsync(TimeSpan.FromSeconds(15), token).ConfigureAwait(false); }
        catch (TimeoutException) { throw new IOException("The business host is unavailable. " + ConnectionHelp); }
    }
    public static async Task<byte[]?> ReceiveFrameAsync(WebSocket socket, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return null;
            if (result.MessageType != WebSocketMessageType.Text || output.Length + result.Count > EncryptedFrames.MaxFrameBytes)
                throw new IOException("Relay frame limit exceeded.");
            output.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return output.ToArray();
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stopping.Cancel(); socket.Abort();
        if (receiving is not null) await receiving.ConfigureAwait(false);
        await Task.WhenAll(requests.Values).ConfigureAwait(false);
        socket.Dispose(); stopping.Dispose(); sending.Dispose();
        workers.Dispose();
    }
}
