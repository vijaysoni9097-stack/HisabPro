using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using HisabPro.Sync;

namespace HisabPro.Relay;

public sealed class RelayRooms
{
    private sealed class Peer(Guid id, bool host, WebSocket socket)
    {
        public Guid Id { get; } = id;
        public bool Host { get; } = host;
        public WebSocket Socket { get; } = socket;
        public Channel<byte[]> Outbox { get; } = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.Wait });
    }
    private sealed class Room { public ConcurrentDictionary<Guid, Peer> Peers { get; } = new(); }
    private readonly Dictionary<string, Room> rooms = new(StringComparer.Ordinal);
    private readonly object gate = new();
    public async Task AcceptAsync(HttpContext context)
    {
        var roomId = (string)context.Request.RouteValues["room"]!;
        var device = Guid.Parse((string)context.Request.RouteValues["device"]!);
        var authorization = context.Request.Headers.Authorization.ToString();
        if (!context.WebSockets.IsWebSocketRequest || authorization.Length != 71 || !authorization.StartsWith("Bearer ", StringComparison.Ordinal))
        { context.Response.StatusCode = 401; return; }
        try
        {
            var expected = Convert.ToHexString(SHA256.HashData(Convert.FromHexString(authorization[7..])));
            if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(expected), System.Text.Encoding.ASCII.GetBytes(roomId)))
            { context.Response.StatusCode = 401; return; }
        }
        catch (FormatException) { context.Response.StatusCode = 401; return; }
        var host = context.Request.Headers["X-HisabPro-Host"] == "1";
        Room room;
        // The global room and device limits also bound memory use when credentials are self-created.
        lock (gate)
        {
            if (!rooms.TryGetValue(roomId, out room!))
            {
                if (rooms.Count >= 32) { context.Response.StatusCode = 503; return; }
                rooms[roomId] = room = new();
            }
            if (rooms.Values.Sum(r => r.Peers.Count) >= 32 || room.Peers.Count >= 8 || room.Peers.ContainsKey(device) || (host && room.Peers.Values.Any(p => p.Host)))
            { context.Response.StatusCode = 409; return; }
        }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var peer = new Peer(device, host, socket);
        lock (gate)
        {
            if (rooms.Values.Sum(r => r.Peers.Count) >= 32 || room.Peers.Count >= 8 || (host && room.Peers.Values.Any(p => p.Host)) || !room.Peers.TryAdd(device, peer)) { socket.Abort(); return; }
        }
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var writer = WriteAsync(peer, stopped.Token);
        try
        {
            NotifyHost(room);
            var window = DateTime.UtcNow; var messages = 0; long bytesInWindow = 0;
            while (!stopped.IsCancellationRequested)
            {
                var data = await RelayConnection.ReceiveFrameAsync(socket, stopped.Token);
                if (data is null) break;
                if (DateTime.UtcNow - window > TimeSpan.FromSeconds(10)) { window = DateTime.UtcNow; messages = 0; bytesInWindow = 0; }
                bytesInWindow += data.Length;
                if (++messages > 400 || bytesInWindow > 16 * 1024 * 1024) break;
                var frame = JsonSerializer.Deserialize<RelayFrame>(data);
                if (frame is null || frame.Sender != device || frame.Recipient == device) break;
                if (room.Peers.TryGetValue(frame.Recipient, out var target) && (peer.Host || target.Host))
                {
                    // Do not persist or queue messages for disconnected devices. Backpressure disconnects
                    // slow peers, rather than holding an unbounded buffer of encrypted business data.
                    if (!target.Outbox.Writer.TryWrite(data)) target.Socket.Abort();
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or JsonException) { }
        finally
        {
            lock (gate)
            {
                room.Peers.TryRemove(device, out _);
                if (room.Peers.IsEmpty && rooms.TryGetValue(roomId, out var current) && ReferenceEquals(current, room)) rooms.Remove(roomId);
            }
            var left = JsonSerializer.SerializeToUtf8Bytes(new { PeerLeft = device });
            foreach (var target in room.Peers.Values) target.Outbox.Writer.TryWrite(left);
            NotifyHost(room);
            stopped.Cancel(); socket.Abort(); peer.Outbox.Writer.TryComplete();
            try { await writer; } catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
        }
    }
    private static void NotifyHost(Room room)
    {
        var presence = JsonSerializer.SerializeToUtf8Bytes(new { Host = room.Peers.Values.FirstOrDefault(p => p.Host)?.Id ?? Guid.Empty });
        foreach (var peer in room.Peers.Values) if (!peer.Outbox.Writer.TryWrite(presence)) peer.Socket.Abort();
    }
    private static async Task WriteAsync(Peer peer, CancellationToken token)
    {
        try
        {
            await foreach (var bytes in peer.Outbox.Reader.ReadAllAsync(token))
                await peer.Socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, token);
        }
        catch { peer.Socket.Abort(); throw; }
    }
}
