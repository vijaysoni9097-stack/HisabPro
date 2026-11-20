using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Sync;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SQLitePCL;

namespace HisabPro.Infrastructure.Sync;

// One host-side SQLite connection per remote DbContext: transactions and all existing
// invoice/stock checks run against the same database used by the host's own UI.
public sealed class HostedDatabase(Func<HisabProDbContext> factory, Func<bool>? canWrite = null) : IAsyncDisposable
{
    private sealed class Session(HisabProDbContext database)
    {
        public HisabProDbContext Database { get; } = database;
        public SemaphoreSlim Gate { get; } = new(1,1);
        public DateTime LastUsed { get; set; } = DateTime.UtcNow;
        public DbTransaction? Transaction { get; set; }
    }
    private readonly ConcurrentDictionary<(Guid Peer, Guid Session), Session> sessions = new();
    private readonly SemaphoreSlim opening = new(1, 1);
    private readonly CancellationTokenSource stopping = new();
    private Task? cleanup;
    private int disposed;
    public string SchemaId
    {
        get { using var database = factory(); return SyncSchema.Fingerprint(database.Database.GetMigrations()); }
    }
    public async Task<string> HandleAsync(Guid peer, RpcMessage rpc)
    {
        if (rpc.Operation != "database/1") throw new InvalidOperationException("Unsupported sync protocol.");
        var request = JsonSerializer.Deserialize<DatabaseRequest>(rpc.Body) ?? throw new FormatException();
        var result = await ExecuteAsync(peer, request).ConfigureAwait(false);
        return JsonSerializer.Serialize(result);
    }
    public async Task<DatabaseResult> ExecuteAsync(Guid peer, DatabaseRequest request, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        var key = (peer, request.Session);
        if (request.Action == "open")
        {
            await opening.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                if (sessions.ContainsKey(key)) return new([]);
                if (sessions.Count >= 64 || sessions.Keys.Count(k => k.Peer == peer) >= 12)
                    throw new InvalidOperationException("Too many open business sessions.");
                var database = factory();
                try
                {
                    if (request.Sql != SyncSchema.Fingerprint(database.Database.GetMigrations()))
                        throw new InvalidOperationException("Update HisabPro on both devices before syncing. Their database versions differ.");
                    if (!database.Database.GetMigrations().SequenceEqual(await database.Database.GetAppliedMigrationsAsync(token).ConfigureAwait(false)))
                        throw new InvalidOperationException("Update the host before syncing.");
                    await database.Database.OpenConnectionAsync(token).ConfigureAwait(false);
                    var sqlite = (SqliteConnection)database.Database.GetDbConnection();
                    var tables = database.Model.GetEntityTypes().Select(e => e.GetTableName()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    // SQLite enforces this for every compiled statement, including CTEs and batches.
                    // No remote DDL, files, extensions, attachments or credential access.
                    raw.sqlite3_set_authorizer(sqlite.Handle, (user, action, p0, p1, db, trigger) =>
                    {
                        if (action is raw.SQLITE_SELECT or raw.SQLITE_TRANSACTION or raw.SQLITE_SAVEPOINT or raw.SQLITE_RECURSIVE) return raw.SQLITE_OK;
                        if (action == raw.SQLITE_READ && p0 is "json_each" or "json_tree") return raw.SQLITE_OK;
                        if (action is raw.SQLITE_READ or raw.SQLITE_INSERT or raw.SQLITE_UPDATE or raw.SQLITE_DELETE)
                            return tables.Contains(p0) && (action == raw.SQLITE_READ || canWrite?.Invoke() != false) ? raw.SQLITE_OK : raw.SQLITE_DENY;
                        if (action == raw.SQLITE_FUNCTION)
                        {
                            var function = p1?.ToLowerInvariant();
                            return function is "abs" or "changes" or "coalesce" or "count" or "date" or "datetime" or "glob" or "instr" or "julianday" or "length" or "like" or "lower" or "ltrim" or "max" or "min" or "nullif" or "round" or "rtrim" or "strftime" or "substr" or "sum" or "total" or "trim" or "upper" or "json_extract" or "json_each" or "ef_add" or "ef_compare" or "ef_divide" or "ef_mod" or "ef_multiply" or "ef_negate" or "ef_avg" or "ef_sum" or "ef_max" or "ef_min" or "regexp"
                                ? raw.SQLITE_OK : raw.SQLITE_DENY;
                        }
                        return raw.SQLITE_DENY;
                    }, null);
                    sessions[key] = new(database);
                    cleanup ??= CleanupIdleSessionsAsync();
                }
                catch { await database.DisposeAsync().ConfigureAwait(false); throw; }
            }
            finally { opening.Release(); }
            return new([]);
        }
        if (!sessions.TryGetValue(key, out var session)) throw new IOException("Reconnect to the host before syncing.");
        await session.Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            session.LastUsed = DateTime.UtcNow;
            var connection = session.Database.Database.GetDbConnection();
            switch (request.Action)
            {
                case "close":
                    sessions.TryRemove(key, out _);
                    if (session.Transaction is not null) await session.Transaction.DisposeAsync().ConfigureAwait(false);
                    ClearAuthorizer(session.Database);
                    await session.Database.DisposeAsync().ConfigureAwait(false);
                    return new([]);
                case "begin":
                    if (session.Transaction is not null) throw new InvalidOperationException("A transaction is already active.");
                    session.Transaction = await connection.BeginTransactionAsync(token).ConfigureAwait(false);
                    return new([]);
                case "commit":
                    await session.Transaction!.CommitAsync(token).ConfigureAwait(false);
                    await session.Transaction.DisposeAsync().ConfigureAwait(false); session.Transaction = null;
                    return new([]);
                case "rollback":
                    if (session.Transaction is not null) { await session.Transaction.RollbackAsync(token).ConfigureAwait(false); await session.Transaction.DisposeAsync().ConfigureAwait(false); session.Transaction = null; }
                    return new([]);
                case "sql":
                    if (request.Sql is null || request.Sql.Length > 256_000 || request.Parameters?.Length > 1000) throw new InvalidOperationException("Query limit exceeded.");
                    await using (var command = connection.CreateCommand())
                    {
                        command.CommandText = request.Sql; command.CommandTimeout = 5; command.Transaction = session.Transaction;
                        foreach (var parameter in request.Parameters ?? [])
                        {
                            var value = command.CreateParameter(); value.ParameterName = parameter.Name;
                            value.DbType = parameter.Type; value.Value = parameter.Value.ToObject(); command.Parameters.Add(value);
                        }
                        await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
                        var sets = new List<RowSet>(); var size = 0;
                        do
                        {
                            var names = Enumerable.Range(0,reader.FieldCount).Select(reader.GetName).ToArray();
                            var types = Enumerable.Range(0,reader.FieldCount).Select(reader.GetDataTypeName).ToArray();
                            var rows = new List<DbValue[]>();
                            while (await reader.ReadAsync(token).ConfigureAwait(false))
                            {
                                var row = Enumerable.Range(0,reader.FieldCount).Select(i => DbValue.From(reader.GetValue(i))).ToArray();
                                size += row.Sum(v => (v.Value?.Length ?? 0) + 40);
                                if (size > 1_000_000 || rows.Count >= 10_000) throw new InvalidOperationException("This query is too large to sync.");
                                rows.Add(row);
                            }
                            sets.Add(new(names,types,rows.ToArray()));
                        } while (await reader.NextResultAsync(token).ConfigureAwait(false));
                        return new(sets.ToArray(), reader.RecordsAffected);
                    }
                default: throw new InvalidOperationException("Unsupported database operation.");
            }
        }
        finally { session.Gate.Release(); }
    }
    public async Task ClosePeerAsync(Guid peer)
    {
        foreach (var key in sessions.Keys.Where(k => k.Peer == peer).ToArray())
            await CloseSessionAsync(key).ConfigureAwait(false);
    }
    private async Task CloseSessionAsync((Guid Peer, Guid Session) key, bool onlyIfIdle = false)
    {
        if (!sessions.TryGetValue(key, out var session)) return;
        await session.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (onlyIfIdle && DateTime.UtcNow - session.LastUsed < TimeSpan.FromSeconds(30)) return;
            if (!sessions.TryRemove(key, out _)) return;
            if (session.Transaction is not null) await session.Transaction.DisposeAsync().ConfigureAwait(false);
            ClearAuthorizer(session.Database);
            await session.Database.DisposeAsync().ConfigureAwait(false);
        }
        finally { session.Gate.Release(); }
    }
    private async Task CleanupIdleSessionsAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stopping.Token).ConfigureAwait(false))
                foreach (var key in sessions.Keys) await CloseSessionAsync(key, onlyIfIdle: true).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }
    private static void ClearAuthorizer(HisabProDbContext database)
    {
        // A pooled physical SQLite handle may subsequently be used by the local UI or migrations.
        if (database.Database.GetDbConnection() is SqliteConnection { State: System.Data.ConnectionState.Open } connection)
            raw.sqlite3_set_authorizer(connection.Handle, (strdelegate_authorizer)null!, null);
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stopping.Cancel();
        if (cleanup is not null) await cleanup.ConfigureAwait(false);
        await opening.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var peer in sessions.Keys.Select(k => k.Peer).Distinct().ToArray()) await ClosePeerAsync(peer).ConfigureAwait(false);
        }
        finally { opening.Release(); }
        stopping.Dispose();
    }
}
