using System.Text.Json;
namespace HisabPro.Sync;
public sealed class RelayDatabase(RelayConnection relay) : IRemoteDatabase
{
    public async Task<DatabaseResult> ExecuteAsync(DatabaseRequest request, CancellationToken token = default)
    {
        try
        {
            if (relay.RemotePeer == Guid.Empty) throw new IOException("The business host is unavailable. " + relay.ConnectionHelp);
            return JsonSerializer.Deserialize<DatabaseResult>(await relay.CallAsync(relay.RemotePeer, "database/1", request, token).ConfigureAwait(false))
                ?? throw new IOException("The host returned an invalid response.");
        }
        catch (IOException exception) { throw new InvalidOperationException(exception.Message, exception); }
    }
}
