using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace HisabPro.Sync;

// One in-memory room on the desktop. It routes encrypted envelopes, never business records.
internal sealed class LocalPairingRoom : IDisposable
{
    private sealed class Peer(Guid id, bool host, WebSocket socket)
    {
        public Guid Id { get; } = id;
        public bool IsHost { get; } = host;
        public WebSocket Socket { get; } = socket;
        public Channel<byte[]> Outbox { get; } = Channel.CreateBounded<byte[]>(4);
    }
    private readonly Dictionary<Guid, Peer> peers = [];
    private readonly object gate = new();
    private bool disposed;
    public async Task RunAsync(Guid id, bool host, WebSocket socket, CancellationToken token)
    {
        var peer = new Peer(id, host, socket);
        lock (gate)
        {
            if (disposed || peers.Count >= 8 || peers.ContainsKey(id) || (host && peers.Values.Any(item => item.IsHost)))
            { socket.Abort(); return; }
            peers.Add(id, peer);
            NotifyHost();
        }
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
        var writer = WriteAsync(peer, stopping.Token);
        try
        {
            var window = DateTime.UtcNow; var messages = 0; long bytes = 0;
            while (!token.IsCancellationRequested)
            {
                var data = await RelayConnection.ReceiveFrameAsync(socket, stopping.Token).ConfigureAwait(false);
                if (data is null) break;
                if (DateTime.UtcNow - window > TimeSpan.FromSeconds(10)) { window = DateTime.UtcNow; messages = 0; bytes = 0; }
                bytes += data.Length;
                if (++messages > 400 || bytes > 16 * 1024 * 1024) break;
                var frame = JsonSerializer.Deserialize<RelayFrame>(data);
                if (frame is null || frame.Sender != id || frame.Recipient == id) break;
                lock (gate)
                    if (peers.TryGetValue(frame.Recipient, out var recipient) && (host || recipient.IsHost))
                        if (!recipient.Outbox.Writer.TryWrite(data)) recipient.Socket.Abort();
            }
        }
        catch (Exception exception) when (exception is IOException or WebSocketException or JsonException or OperationCanceledException) { }
        finally
        {
            lock (gate)
            {
                peers.Remove(id);
                var left = JsonSerializer.SerializeToUtf8Bytes(new { PeerLeft = id });
                foreach (var other in peers.Values) if (!other.Outbox.Writer.TryWrite(left)) other.Socket.Abort();
                NotifyHost();
            }
            stopping.Cancel(); socket.Abort(); peer.Outbox.Writer.TryComplete();
            try { await writer.ConfigureAwait(false); }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or IOException) { }
        }
    }
    private void NotifyHost()
    {
        var notice = JsonSerializer.SerializeToUtf8Bytes(new { Host = peers.Values.FirstOrDefault(peer => peer.IsHost)?.Id ?? Guid.Empty });
        foreach (var peer in peers.Values) if (!peer.Outbox.Writer.TryWrite(notice)) peer.Socket.Abort();
    }
    private static async Task WriteAsync(Peer peer, CancellationToken token)
    {
        try
        {
            await foreach (var message in peer.Outbox.Reader.ReadAllAsync(token).ConfigureAwait(false))
                await peer.Socket.SendAsync(message.AsMemory(), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
        }
        catch { peer.Socket.Abort(); throw; }
    }
    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            foreach (var peer in peers.Values) peer.Socket.Abort();
        }
    }
}
